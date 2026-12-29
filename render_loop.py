from PIL import Image
from pathlib import Path
frames=[]
for f in sorted(Path('frames').glob('*.png')):
    im=Image.open(f).convert('RGBA')
    bg=Image.new('RGB',im.size,'#101C2B')
    bg.paste(im,mask=im.getchannel('A'))
    rgb=bg.resize((960,540),Image.Resampling.LANCZOS)
    if not frames: palette=rgb.quantize(128)
    frames.append(rgb.quantize(palette=palette,dither=Image.Dither.NONE))
frames[0].save('Yukimi-Live.gif',save_all=True,append_images=frames[1:],duration=100,loop=0,optimize=False)
frames[0].save('still.png')
print(Image.open('Yukimi-Live.gif').n_frames)
