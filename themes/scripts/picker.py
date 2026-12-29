import tkinter as tk

def run(library,apply,status):
    cat=library()
    root=tk.Tk()
    root.title('Hearth   /   Codex themes')
    root.configure(bg='#17181c')
    root.geometry('790x510')
    root.minsize(690,460)
    bg='#17181c'
    def label(parent,text,size=11,**options):
        return tk.Label(parent,text=text,font=('Segoe UI',size),bg=options.pop('bg',bg),fg=options.pop('fg','#faf7ef'),**options)
    left=tk.Frame(root,bg=bg)
    left.pack(side='left',fill='y',padx=22,pady=20)
    title=label(left,'Themes',19)
    title.pack(anchor='w')
    query=tk.StringVar()
    entry=tk.Entry(left,textvariable=query,font=('Segoe UI',12),relief='flat',bg='#303138',fg='white',insertbackground='white',width=26)
    entry.pack(fill='x',pady=(13,6),ipady=5)
    label(left,'Search by name, light or dark',9,fg='#b0b2be').pack(anchor='w')
    items=tk.Listbox(left,relief='flat',bd=0,bg=bg,fg='#eaeaf0',highlightthickness=0,selectbackground='#434651',selectforeground='white',font=('Segoe UI',12),activestyle='none',exportselection=False)
    items.pack(fill='both',expand=True,pady=9)
    right=tk.Frame(root,bg=bg)
    right.pack(fill='both',expand=True,padx=(0,22),pady=24)
    info=label(right,'',10,fg='#c6c6cd',anchor='w',wraplength=380,justify='left')
    info.pack(side='bottom',fill='x',pady=(10,0))
    controls=tk.Frame(right,bg=bg)
    controls.pack(side='bottom',fill='x',pady=(16,0))
    preview=tk.Frame(right)
    preview.pack(fill='both',expand=True)
    keys=[]
    def select(event=None):
        if not items.curselection():return
        key=keys[items.curselection()[0]]
        p=cat[key]
        for child in preview.winfo_children():child.destroy()
        preview.configure(bg=p['surface'])
        def line(text,color,size=11,space=3):
            label(preview,text,size,bg=p['surface'],fg=p[color]).pack(anchor='w',padx=20,pady=space)
        line(p['name'],'ink',17,14)
        line(p['mode'].upper()+'    /    '+p['code'],'accent')
        line('$themes    '+key,'skill',11,12)
        line('What should we build today?','ink',13)
        line('−  const theme = previous','removed')
        line('+  const theme = selected','added')
        row=tk.Frame(preview,bg=p['surface'])
        row.pack(fill='x',padx=20,pady=18)
        for k in ['accent','ink','skill','added','removed']:
            tk.Frame(row,bg=p[k],height=13).pack(side='left',fill='x',expand=True,padx=2)
        use.configure(bg=p['accent'],fg=p['surface'])
    def update(*args):
        items.delete(0,'end')
        q=query.get().casefold()
        keys[:]=sorted((k for k,p in cat.items() if q in (k+' '+p['mode']+' '+p['name']).casefold()),key=lambda k:cat[k]['name'])
        for k in keys:items.insert('end',cat[k]['name'])
        title.configure(text='Themes   ·   '+str(len(keys)))
        use.configure(state='normal' if keys else 'disabled')
        if keys:
            items.selection_set(0)
            select()
        else:
            for child in preview.winfo_children():child.destroy()
            preview.configure(bg=bg)
            label(preview,'No matching themes').pack(pady=50)
    def commit(undo=False):
        if not undo and not items.curselection():return
        try:
            result=apply(None if undo else keys[items.curselection()[0]])
            info.configure(text=('Restored' if undo else 'Saved')+' · '+(', '.join(result['active']) or result['mode'])+'. Reopen Codex if colors stay unchanged.')
        except Exception as ex:info.configure(text=str(ex))
    def button(text,action):
        b=tk.Button(controls,text=text,command=action,font=('Segoe UI',11,'bold'),relief='flat',bg='#393a42',fg='white',cursor='hand2',padx=18,pady=7)
        b.pack(side='right',padx=4)
        return b
    use=button('Apply theme',commit)
    button('Undo',lambda:commit(True))
    items.bind('<<ListboxSelect>>',select)
    items.bind('<Double-Button-1>',lambda e:commit())
    root.bind('<Return>',lambda e:commit())
    root.bind('<Escape>',lambda e:root.destroy())
    query.trace_add('write',update)
    update()
    active=status()['active']
    info.configure(text='Current · '+(', '.join(active) or 'Codex settings')+'    /    Enter applies the preview.')
    entry.focus_set()
    def refresh():
        nonlocal cat,active
        try:
            latest=library()
            selected=status()["active"]
            if latest!=cat:
                cat=latest
                update()
            if selected!=active:
                active=selected
                info.configure(text="Current · "+(", ".join(active) or "Codex settings"))
        except (ValueError,OSError):
            pass
        root.after(2000,refresh)
    root.after(2000,refresh)
    root.mainloop()
