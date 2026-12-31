from PIL import Image, ImageDraw, ImageFilter
import os, math
OUT = os.path.join(os.path.dirname(__file__), '..', 'TheDownIsland', 'Assets')
os.makedirs(OUT, exist_ok=True)
S = 1024
def lerp(a,b,t): return tuple(int(a[i]+(b[i]-a[i])*t) for i in range(len(a)))
def gradient(size, top, bottom, diag=False):
    w,h=size; img=Image.new('RGB',(w,h)); px=img.load()
    for y in range(h):
        for x in range(w):
            t = ((x/w)*0.35+(y/h)*0.65) if diag else (y/(h-1))
            px[x,y]=lerp(top,bottom,t)
    return img
# base tile gradient
bg = gradient((S,S),(15,28,46),(5,9,16),True).convert('RGBA')
mask = Image.new('L',(S,S),0); ImageDraw.Draw(mask).rounded_rectangle((40,40,S-40,S-40),radius=230,fill=255)
tile = Image.new('RGBA',(S,S),(0,0,0,0)); tile.paste(bg,(0,0),mask)
d = ImageDraw.Draw(tile)
# inner subtle vignette / highlight
glow = Image.new('RGBA',(S,S),(0,0,0,0)); gd=ImageDraw.Draw(glow)
gd.ellipse((160,40,860,560), fill=(55,230,220,75)); gd.ellipse((220,430,820,880), fill=(124,92,255,55))
glow=glow.filter(ImageFilter.GaussianBlur(120)); tile=Image.alpha_composite(tile, Image.composite(glow, Image.new('RGBA',(S,S),(0,0,0,0)), mask)); d=ImageDraw.Draw(tile)
# border
d.rounded_rectangle((40,40,S-40,S-40),radius=230,outline=(120,180,210,85),width=7)
# symbol glow layer
sym = Image.new('RGBA',(S,S),(0,0,0,0)); sd=ImageDraw.Draw(sym)
C1=(52,244,214); C2=(70,166,255); C3=(132,102,255)
def draw_capsule(draw, box, col):
    draw.rounded_rectangle(box, radius=(box[3]-box[1])//2, fill=col)
draw_capsule(sd,(196,192,828,334),(255,255,255,255))
# chevrons
for i,(y,col) in enumerate([(455,(255,255,255,255)),(610,(255,255,255,255))]):
    pts=[(286,y-55),(512,y+95),(738,y-55)]
    sd.line(pts, fill=col, width=74, joint='curve')
    for p in (pts[0],pts[-1]):
        sd.ellipse((p[0]-37,p[1]-37,p[0]+37,p[1]+37), fill=col)
# make gradient colored symbol by masking
symmask = sym.split()[3]
grad = gradient((S,S),C1,C3,True).convert('RGBA')
# capsule more cyan-to-blue, chevrons cyan-to-violet
bar = Image.new('RGBA',(S,S),(0,0,0,0)); bd=ImageDraw.Draw(bar); draw_capsule(bd,(196,192,828,334),(255,255,255,255))
chevmask = Image.new('L',(S,S),0); cd=ImageDraw.Draw(chevmask)
for y in (455,610):
    pts=[(286,y-55),(512,y+95),(738,y-55)]
    cd.line(pts, fill=255, width=74, joint='curve')
    for p in (pts[0],pts[-1]): cd.ellipse((p[0]-37,p[1]-37,p[0]+37,p[1]+37), fill=255)
bar_rgb = gradient((S,S),C1,C2,True).convert('RGBA'); chev_rgb = gradient((S,S),(66,238,225),(132,102,255),True).convert('RGBA')
symbol = Image.new('RGBA',(S,S),(0,0,0,0)); symbol.paste(bar_rgb,(0,0),bar.split()[3]); symbol.paste(chev_rgb,(0,0),chevmask)
# glow from symbol
baseglow = Image.new('RGBA',(S,S),(0,0,0,0)); baseglow.paste(symbol,(0,0),symbol.split()[3]); baseglow=baseglow.filter(ImageFilter.GaussianBlur(36))
# brighten glow
r,g,b,a=baseglow.split(); a=a.point(lambda v: min(255,int(v*1.5))); baseglow=Image.merge('RGBA',(r,g,b,a))
tile=Image.alpha_composite(tile, Image.composite(baseglow, Image.new('RGBA',(S,S),(0,0,0,0)), mask))
tile=Image.alpha_composite(tile, symbol)
# small bright core dot on bar
d=ImageDraw.Draw(tile); d.rounded_rectangle((470,244,554,282),radius=19,fill=(8,18,32,220)); d.ellipse((496,250,528,276),fill=(235,255,252,255))
# top specular
spec=Image.new('RGBA',(S,S),(0,0,0,0)); sp=ImageDraw.Draw(spec); sp.rounded_rectangle((74,74,S-74,S-74),radius=200,outline=(255,255,255,28),width=8)
tile=Image.alpha_composite(tile,spec)
# save
logo=tile.resize((512,512),Image.LANCZOS); logo.save(os.path.join(OUT,'logo.png'))
tile.resize((256,256),Image.LANCZOS).save(os.path.join(OUT,'logo_256.png'))
# ico with multiple sizes
sizes=[256,128,64,48,32,24,16]
tile.resize((256,256),Image.LANCZOS).save(os.path.join(OUT,'app.ico'),format='ICO',sizes=[(s,s) for s in sizes])
print('saved',OUT)
