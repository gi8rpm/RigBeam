# Draws RigBeam's icon: a three-element beam with a signal arc.
from PIL import Image, ImageDraw
import sys
S=1024; im=Image.new("RGBA",(S,S),(0,0,0,0)); d=ImageDraw.Draw(im)
d.rounded_rectangle((32,32,S-32,S-32),190,fill=(34,39,46,255))
w=(236,239,243,255); a=(255,183,77,255)
d.rounded_rectangle((190,600,834,650),25,fill=w)
for x,h in((250,300),(480,240),(690,185)): d.rounded_rectangle((x-27,625-h,x+27,625+h),27,fill=a)
im.save(sys.argv[1],sizes=[(n,n) for n in(16,24,32,48,64,128,256)])
im.resize((256,256)).save(sys.argv[1].replace(".ico",".png"))
