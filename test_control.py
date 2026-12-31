import _winapi
import atexit
import ctypes
import hashlib
import json
import os
import pathlib
import subprocess
import sys
import tempfile
import threading
import time
import unittest
from unittest import mock

_BOOT_TMP=tempfile.TemporaryDirectory(prefix='hearth_ctrl_boot_')
atexit.register(_BOOT_TMP.cleanup)
os.environ['HEARTH_TEST_ROOT']=_BOOT_TMP.name
os.environ['CODEX_HOME']=str(pathlib.Path(_BOOT_TMP.name)/'ignored-codex')
os.environ['LOCALAPPDATA']=str(pathlib.Path(_BOOT_TMP.name)/'localappdata')

WORKTREE=pathlib.Path(__file__).resolve().parent
SCRIPT=WORKTREE/'themes/scripts/themes.py'
sys.path.insert(0,str(WORKTREE/'themes/scripts'))
import themes as t

_k32=ctypes.WinDLL('kernel32',use_last_error=True)
_k32.CreateEventW.argtypes=[ctypes.c_void_p,ctypes.c_int,ctypes.c_int,ctypes.c_wchar_p]
_k32.CreateEventW.restype=ctypes.c_void_p
_k32.CreateNamedPipeW.argtypes=[ctypes.c_wchar_p,ctypes.c_uint,ctypes.c_uint,ctypes.c_uint,ctypes.c_uint,ctypes.c_uint,ctypes.c_uint,ctypes.c_void_p]
_k32.CreateNamedPipeW.restype=ctypes.c_void_p
_k32.CloseHandle.argtypes=[ctypes.c_void_p]
_k32.CloseHandle.restype=ctypes.c_int

_adv=ctypes.WinDLL('advapi32',use_last_error=True)
_adv.InitializeSecurityDescriptor.argtypes=[ctypes.c_void_p,ctypes.c_uint]
_adv.InitializeSecurityDescriptor.restype=ctypes.c_int
_adv.SetSecurityDescriptorDacl.argtypes=[ctypes.c_void_p,ctypes.c_int,ctypes.c_void_p,ctypes.c_int]
_adv.SetSecurityDescriptorDacl.restype=ctypes.c_int


def until_the_client_leaves(pipe):
    """The client closes the pipe once it has the whole reply."""
    try:
        ov,err=_winapi.ReadFile(pipe,1,overlapped=True)
        if err==_winapi.ERROR_IO_PENDING:_winapi.WaitForSingleObject(ov.event,5000)
        ov.GetOverlappedResult(False)
    except OSError:pass


class _SECURITY_ATTRIBUTES(ctypes.Structure):
    _fields_=[('nLength',ctypes.c_uint),('lpSecurityDescriptor',ctypes.c_void_p),('bInheritHandle',ctypes.c_int)]


class ControlPipeTests(unittest.TestCase):
    def setUp(self):
        self._tmp=tempfile.TemporaryDirectory(prefix='hearth_ctrl_CaseMixed_')
        self.addCleanup(self._tmp.cleanup)
        self.root=pathlib.Path(self._tmp.name)
        os.environ['HEARTH_TEST_ROOT']=str(self.root)
        os.environ['CODEX_HOME']=str(self.root/'ignored-codex-env')
        if hasattr(t,'init_paths'):
            t.init_paths()
        self.expected_suffix='.'+hashlib.sha256(str(self.root).encode('utf-8')).hexdigest()[:12]
        self.assertEqual(getattr(t,'SUFFIX',None),self.expected_suffix,'isolation suffix missing — refusing IPC')
        self.assertTrue(t.PIPE.endswith(self.expected_suffix))
        self.assertTrue(t.SHOW_EVENT.endswith(self.expected_suffix))
        self.assertTrue(t.OP_MUTEX.endswith(self.expected_suffix))
        self.assertEqual(t.HOME,self.root/'codex')
        self.assertEqual(t.DATA,self.root)
        t.HOME.mkdir(parents=True,exist_ok=True)
        (t.HOME/'config.toml').write_text("model='gpt'\n",encoding='utf-8')

    def test_suffix_is_case_sensitive_raw_utf8_and_requires_abs_path(self):
        raw=str(self.root)
        self.assertNotEqual(raw,raw.lower())
        lower_suffix='.'+hashlib.sha256(raw.lower().encode('utf-8')).hexdigest()[:12]
        self.assertNotEqual(self.expected_suffix,lower_suffix)
        self.assertEqual(t.SUFFIX,self.expected_suffix)
        os.environ['HEARTH_TEST_ROOT']='relative/path'
        try:
            with self.assertRaises(ValueError):
                t.init_paths()
        finally:
            os.environ['HEARTH_TEST_ROOT']=raw
            t.init_paths()

    def test_busy_pipe_231_retries_and_old_reply_adds_note(self):
        # Two instances, so that the pipe exists all the time. Without one, the client would take Hearth for not running.
        srv=_winapi.CreateNamedPipe(t.PIPE,_winapi.PIPE_ACCESS_DUPLEX|_winapi.FILE_FLAG_OVERLAPPED,0,2,4096,4096,0,0)
        blocker=_winapi.CreateFile(t.PIPE,_winapi.GENERIC_READ|_winapi.GENERIC_WRITE,0,0,_winapi.OPEN_EXISTING,_winapi.FILE_FLAG_OVERLAPPED,0)
        busy=threading.Event()
        create=_winapi.CreateFile
        def noticing(*args):
            try:return create(*args)
            except OSError as e:
                if e.winerror==231:busy.set()
                raise
        received=[]
        def release_and_serve():
            busy.wait(5)
            srv2=_winapi.CreateNamedPipe(t.PIPE,_winapi.PIPE_ACCESS_DUPLEX|_winapi.FILE_FLAG_OVERLAPPED,0,2,4096,4096,0,0)
            _winapi.CloseHandle(blocker)
            _winapi.CloseHandle(srv)
            try:
                ov=_winapi.ConnectNamedPipe(srv2,overlapped=True)
                _winapi.WaitForSingleObject(ov.event,2000)
                ov.GetOverlappedResult(True)
                ov_r,err=_winapi.ReadFile(srv2,1024,overlapped=True)
                if err==_winapi.ERROR_IO_PENDING:_winapi.WaitForSingleObject(ov_r.event,2000)
                n,_=ov_r.GetOverlappedResult(True)
                received.append(json.loads(bytes(ov_r.getbuffer()[:n]).decode('utf-8')))
                reply=json.dumps({'scene':'yukimi','enabled':True,'visible':True,'controllerVisible':False,'opacity':27,'fps':120}).encode()+b'\n'
                ov_w,err=_winapi.WriteFile(srv2,reply,overlapped=True)
                if err==_winapi.ERROR_IO_PENDING:_winapi.WaitForSingleObject(ov_w.event,2000)
                ov_w.GetOverlappedResult(True)
                until_the_client_leaves(srv2)
            finally:
                _winapi.CloseHandle(srv2)
        th=threading.Thread(target=release_and_serve,daemon=True)
        th.start()
        with mock.patch.object(_winapi,'CreateFile',noticing):
            res=t.control(start=False,timeout=5,action='on',scene='yukimi')
        th.join(5)
        self.assertTrue(busy.is_set(),'the client has to meet a busy pipe first')
        self.assertEqual(received[0]['scene'],'yukimi')
        self.assertTrue(res['enabled'])
        self.assertEqual(res['note'],'Older Hearth renderer. Restart Hearth for full status.')

    def test_protocol_2_reply_has_no_legacy_note(self):
        srv=_winapi.CreateNamedPipe(t.PIPE,_winapi.PIPE_ACCESS_DUPLEX|_winapi.FILE_FLAG_OVERLAPPED,0,1,4096,4096,0,0)
        def serve():
            try:
                ov=_winapi.ConnectNamedPipe(srv,overlapped=True)
                _winapi.WaitForSingleObject(ov.event,2000)
                ov.GetOverlappedResult(True)
                ov_r,err=_winapi.ReadFile(srv,1024,overlapped=True)
                if err==_winapi.ERROR_IO_PENDING:_winapi.WaitForSingleObject(ov_r.event,2000)
                ov_r.GetOverlappedResult(True)
                reply=json.dumps({'protocol':2,'version':'0.2.1','scene':'yukimi','enabled':True,'state':'live','pause':None}).encode()+b'\n'
                ov_w,err=_winapi.WriteFile(srv,reply,overlapped=True)
                if err==_winapi.ERROR_IO_PENDING:_winapi.WaitForSingleObject(ov_w.event,2000)
                ov_w.GetOverlappedResult(True)
                until_the_client_leaves(srv)
            finally:
                _winapi.CloseHandle(srv)
        th=threading.Thread(target=serve,daemon=True)
        th.start()
        res=t.control(start=False,timeout=2.0)
        th.join(2)
        self.assertEqual(res['protocol'],2)
        self.assertNotIn('note',res)

    def test_v01_show_event_without_pipe_blocks_launch_and_caps_status_wait(self):
        # Fast path when nothing is running: immediate None
        t0=time.monotonic()
        self.assertIsNone(t.control(start=False,timeout=1.0))
        self.assertLess(time.monotonic()-t0,0.9,'must not use up the timeout')

        # Hold Show event with no pipe (simulating running v0.1 or hung startup)
        ev=_k32.CreateEventW(None,1,0,t.SHOW_EVENT)
        self.assertTrue(ev)
        launched=[]
        orig_launch=getattr(t,'launch_renderer',None)
        t.launch_renderer=lambda exe:launched.append(exe)
        try:
            self.assertTrue(t.running())
            t1=time.monotonic()
            with self.assertRaises(ValueError) as ctx:
                t.control(start=True,timeout=0.45,action='on')
            elapsed=time.monotonic()-t1
            self.assertEqual(launched,[],'must not launch exe while Show event is alive')
            self.assertGreaterEqual(elapsed,0.35)
            self.assertIn('Hearth',str(ctx.exception))

            # CLI status caps wait at ~1 s
            t2=time.monotonic()
            proc=subprocess.run([sys.executable,'-B',str(SCRIPT),'status'],
                                cwd=str(WORKTREE),env=dict(os.environ),capture_output=True,text=True,timeout=5)
            dt=time.monotonic()-t2
            self.assertLess(dt,2.2,'status probe must cap missing-pipe wait to ~1 s')
            self.assertEqual(proc.returncode,0,'palette status must survive a silent renderer: '+proc.stderr)
            report=json.loads(proc.stdout)
            self.assertIn('Hearth',report['renderer']['error'])
            self.assertEqual(report['active'],[])
        finally:
            if orig_launch is not None:t.launch_renderer=orig_launch
            _k32.CloseHandle(ev)

    def test_quit_exit_race_rechecks_running_and_launches(self):
        ev=_k32.CreateEventW(None,1,0,t.SHOW_EVENT)
        self.assertTrue(ev)
        seen=threading.Event()
        running=t.running
        def noticing():
            alive=running()
            if alive:seen.set()
            return alive
        def dying_previous_instance():
            seen.wait(5)
            _k32.CloseHandle(ev)
        threading.Thread(target=dying_previous_instance,daemon=True).start()

        exe=self.root/'Hearth.exe'
        exe.write_bytes(b'stub')
        orig_rp=t.renderer_path
        orig_launch=getattr(t,'launch_renderer',None)
        launched=[]
        def fake_launch(path):
            launched.append(path)
            def serve_new():
                srv=_winapi.CreateNamedPipe(t.PIPE,_winapi.PIPE_ACCESS_DUPLEX|_winapi.FILE_FLAG_OVERLAPPED,0,1,4096,4096,0,0)
                try:
                    ov=_winapi.ConnectNamedPipe(srv,overlapped=True)
                    _winapi.WaitForSingleObject(ov.event,2000)
                    ov.GetOverlappedResult(True)
                    ov_r,err=_winapi.ReadFile(srv,1024,overlapped=True)
                    if err==_winapi.ERROR_IO_PENDING:_winapi.WaitForSingleObject(ov_r.event,2000)
                    ov_r.GetOverlappedResult(True)
                    ov_w,err=_winapi.WriteFile(srv,b'{"protocol":2,"enabled":true,"scene":"yukimi"}\n',overlapped=True)
                    if err==_winapi.ERROR_IO_PENDING:_winapi.WaitForSingleObject(ov_w.event,2000)
                    ov_w.GetOverlappedResult(True)
                    until_the_client_leaves(srv)
                finally:
                    _winapi.CloseHandle(srv)
            threading.Thread(target=serve_new,daemon=True).start()
        t.renderer_path=lambda:exe
        t.launch_renderer=fake_launch
        t.running=noticing
        try:
            res=t.control(start=True,timeout=5,action='on',scene='yukimi')
            self.assertTrue(seen.is_set(),'the client has to meet the previous instance first')
            self.assertEqual(len(launched),1)
            self.assertEqual(res['scene'],'yukimi')
        finally:
            t.running=running
            t.renderer_path=orig_rp
            if orig_launch is not None:t.launch_renderer=orig_launch

    def test_timeout_after_send_exact_message(self):
        srv=_winapi.CreateNamedPipe(t.PIPE,_winapi.PIPE_ACCESS_DUPLEX|_winapi.FILE_FLAG_OVERLAPPED,0,1,4096,4096,0,0)
        done=threading.Event()
        def stall_server():
            try:
                ov=_winapi.ConnectNamedPipe(srv,overlapped=True)
                _winapi.WaitForSingleObject(ov.event,2000)
                ov.GetOverlappedResult(True)
                ov_r,err=_winapi.ReadFile(srv,1024,overlapped=True)
                if err==_winapi.ERROR_IO_PENDING:_winapi.WaitForSingleObject(ov_r.event,2000)
                ov_r.GetOverlappedResult(True)
                done.wait(1.5)
            finally:
                _winapi.CloseHandle(srv)
        th=threading.Thread(target=stall_server,daemon=True)
        th.start()
        t0=time.monotonic()
        try:
            with self.assertRaises(ValueError) as ctx:
                t.control(start=False,timeout=0.35,action='on')
            self.assertLess(time.monotonic()-t0,1.2)
            self.assertEqual(
                str(ctx.exception),
                'No reply from Hearth. The request was dropped if it had not started. Run status to check.'
            )
        finally:
            done.set()
            th.join(2)

    def test_pipe_access_denied_winerror_5_message(self):
        sd=ctypes.create_string_buffer(64)
        self.assertTrue(_adv.InitializeSecurityDescriptor(sd,1))
        # An ACL without entries denies everyone. Revision 2, size 8, count 0.
        acl=(ctypes.c_ubyte*8)(2,0,8,0,0,0,0,0)
        self.assertTrue(_adv.SetSecurityDescriptorDacl(sd,1,acl,0))
        sa=_SECURITY_ATTRIBUTES(ctypes.sizeof(_SECURITY_ATTRIBUTES),ctypes.addressof(sd),0)
        srv=_k32.CreateNamedPipeW(t.PIPE,3,0,1,1024,1024,0,ctypes.byref(sa))
        self.assertNotEqual(srv,ctypes.c_void_p(-1).value)
        try:
            t0=time.monotonic()
            with self.assertRaises(ValueError) as ctx:
                t.control(start=False,timeout=2.0)
            self.assertLess(time.monotonic()-t0,1.0,'winerror 5 must fail immediately without retry')
            self.assertIn('account',str(ctx.exception).lower())
        finally:
            _k32.CloseHandle(srv)

    def test_operation_mutex_abandoned_and_contention_and_file_lock(self):
        # 1. Keep mutex object alive across child crash so kernel delivers genuine WAIT_ABANDONED_0 (0x80)
        _k32.CreateMutexW.argtypes=[ctypes.c_void_p,ctypes.c_int,ctypes.c_wchar_p]
        _k32.CreateMutexW.restype=ctypes.c_void_p
        keep=_k32.CreateMutexW(None,0,t.OP_MUTEX)
        self.assertTrue(keep)
        try:
            code_abandon=(
                "import ctypes, os\n"
                "k=ctypes.WinDLL('kernel32',use_last_error=True)\n"
                "k.CreateMutexW.argtypes=[ctypes.c_void_p,ctypes.c_int,ctypes.c_wchar_p]\n"
                "k.CreateMutexW.restype=ctypes.c_void_p\n"
                "k.WaitForSingleObject.argtypes=[ctypes.c_void_p,ctypes.c_uint]\n"
                f"h=k.CreateMutexW(None,0,{t.OP_MUTEX!r})\n"
                "assert k.WaitForSingleObject(h,1000)==0\n"
                "os._exit(0)\n"
            )
            subprocess.run([sys.executable,'-B','-c',code_abandon],check=True,timeout=5)
            with t.operation_lock(timeout=0.5):
                pass
        finally:
            _k32.CloseHandle(keep)

        # 2. Subprocess holds OP_MUTEX -> operation_lock times out cleanly without changing files
        ready=self.root/'mutex_ready'
        code_hold=(
            "import ctypes, time, pathlib\n"
            "k=ctypes.WinDLL('kernel32',use_last_error=True)\n"
            "k.CreateMutexW.argtypes=[ctypes.c_void_p,ctypes.c_int,ctypes.c_wchar_p]\n"
            "k.CreateMutexW.restype=ctypes.c_void_p\n"
            f"h=k.CreateMutexW(None,1,{t.OP_MUTEX!r})\n"
            f"pathlib.Path({str(ready)!r}).write_text('1')\n"
            "time.sleep(2.0)\n"
        )
        holder=subprocess.Popen([sys.executable,'-B','-c',code_hold])
        try:
            deadline=time.monotonic()+3
            while not ready.exists() and time.monotonic()<deadline:time.sleep(0.02)
            with self.assertRaises(ValueError) as ctx:
                with t.operation_lock(timeout=0.2):
                    pass
            self.assertIn('in progress',str(ctx.exception).lower())
        finally:
            holder.terminate()
            holder.wait(5)

        # 3. Subprocess holds inner file lock -> lock(timeout=0.2) polls LK_NBLCK and gives clear message
        lock_ready=self.root/'flock_ready'
        t.STORE.mkdir(parents=True,exist_ok=True)
        code_flock=(
            "import msvcrt, time, pathlib\n"
            f"f=open({str(t.STORE/'lock')!r},'a+b')\n"
            "f.seek(0); msvcrt.locking(f.fileno(),msvcrt.LK_NBLCK,1)\n"
            f"pathlib.Path({str(lock_ready)!r}).write_text('1')\n"
            "time.sleep(2.0)\n"
        )
        fholder=subprocess.Popen([sys.executable,'-B','-c',code_flock])
        try:
            deadline=time.monotonic()+3
            while not lock_ready.exists() and time.monotonic()<deadline:time.sleep(0.02)
            with self.assertRaises(ValueError) as ctx:
                with t.lock(timeout=0.2):
                    pass
            self.assertIn('lock',str(ctx.exception).lower())
        finally:
            fholder.terminate()
            fholder.wait(5)


if __name__=='__main__':
    unittest.main(verbosity=2)
