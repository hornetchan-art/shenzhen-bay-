import importlib.util, math, copy, collections
from PIL import Image
spec=importlib.util.spec_from_file_location("u","/home/hatch/workspace/shenzhen-bay-unity/read/tools/u8_bake_frame.py")
u=importlib.util.module_from_spec(spec); spec.loader.exec_module(u)
src="/home/hatch/workspace/browser_downloads/sess-448734289/browser-download-20270101T110314.396748014Z-0-20270101190120_9da22bff.fbx"
ver,roots,footer=u.parse(open(src,'rb').read()); nodes=list(u.walk(roots))
def find(name): return next(n for n in nodes if n.name==name)
verts_node=find('Vertices'); verts=verts_node.props[0][1][1]
V=[verts[i:i+3] for i in range(0,len(verts),3)]
# scale to real cm, width 220 (equal proportion, lan default recommendation)
w=max(v[0] for v in V)-min(v[0] for v in V)
S=220.0/w
print("scale",S,"size cm",[round((max(v[a] for v in V)-min(v[a] for v in V))*S,1) for a in range(3)])
idx_node=find('PolygonVertexIndex'); idx=idx_node.props[0][1][1]
faces=[];cur=[]
for i in idx:
    if i<0: cur.append(~i);faces.append(cur);cur=[]
    else: cur.append(i)
# wheel classification in original units: centres z .363/-.325 y .0775 radius .0775
mats=[]
for f in faces:
    c=[sum(V[i][a] for i in f)/len(f) for a in range(3)]
    m=0
    for zc,mm in ((0.363,2),(-0.325,3)):
        r=math.hypot(c[1]-0.0775,c[2]-zc)
        if abs(c[0])>0.145 and r<0.079 and c[1]<0.165:
            m=mm
    mats.append(m)
print("wheel faces",collections.Counter(mats))
# rear window: cut the original dark rear-window faces out first, then add a
# glass pane + black liner (lan 2027-01-01: 后玻璃要先抠掉再加; front
# windscreen has no real glass, leave it - 前玻璃没有就不用加). Faces are
# picked by position/normal AND dark non-blue texture colour so the blue
# tailgate and red tail lights stay.
uvs0=find('UV').props[0][1][1]; UV0=[uvs0[i:i+2] for i in range(0,len(uvs0),2)]
uvidx0=find('UVIndex').props[0][1][1]
tex0=Image.open("/home/hatch/workspace/hunyuan-bayspeed-mpv/render/texture_pbr_20260108.jpeg").convert('RGB')
TW,TH=tex0.size; TP=tex0.load()
cut=set(); k=0
for fi,f in enumerate(faces):
    fuv=[UV0[uvidx0[k+j]] for j in range(len(f))]; k+=len(f)
    c=[sum(V[i][a] for i in f)/len(f) for a in range(3)]
    a,b,d=[V[f[0]],V[f[1]],V[f[2]]]
    uu=[b[i]-a[i] for i in range(3)]; vv=[d[i]-a[i] for i in range(3)]
    nz=uu[0]*vv[1]-uu[1]*vv[0]; nl=math.sqrt(sum(x*x for x in [uu[1]*vv[2]-uu[2]*vv[1],uu[2]*vv[0]-uu[0]*vv[2],nz])) or 1
    uu_=sum(q[0] for q in fuv)/len(fuv)%1; vv_=sum(q[1] for q in fuv)/len(fuv)%1
    r,g,bb=TP[int(uu_*(TW-1)),int((1-vv_)*(TH-1))]
    if -0.195<c[0]<0.19 and 0.275<c[1]<0.372 and c[2]<-0.52 and nz/nl<-0.4 and r<75 and g<85 and bb<100 and bb-r<35:
        cut.add(fi)
print("rear window faces cut",len(cut))
# per-polygon-vertex normal/uv index slices, kept faces only
nidx0=find('NormalsIndex').props[0][1][1]
kept=[]; kept_mats=[]; kept_nidx=[]; kept_uvidx=[]; k=0
for fi,f in enumerate(faces):
    if fi not in cut:
        kept.append(f); kept_mats.append(mats[fi])
        kept_nidx+=nidx0[k:k+len(f)]; kept_uvidx+=uvidx0[k:k+len(f)]
    k+=len(f)
faces, mats = kept, kept_mats
# glass panes both sides + black liner inside
# polygon (z,y,xabs): rear-bottom, rear-top, top-front, slope, front-bottom
shape=[(0.030,0.258,0.204),(0.030,0.362,0.184),(0.165,0.362,0.184),(0.235,0.272,0.200),(0.225,0.258,0.204)]
new_faces=[]; new_mats=[]
base=len(V)
for side in (1,-1):
    for layer,mat,inset in ((0,1,0.0),(1,4,0.010)):
        pts=[]
        for z,y,xa in shape:
            x=side*(xa-inset) - 0.003  # body centre offset
            pts.append(len(V)); V.append([x,y,z])
        # fan triangulate; winding outward: for +x side, viewed from +x, order should be CCW in (z,y)? 
        # normal = cross(b-a,c-a); test and flip if needed
        tris=[(pts[0],pts[1],pts[2]),(pts[0],pts[2],pts[3]),(pts[0],pts[3],pts[4])]
        for t in tris:
            a,b,c=[V[i] for i in t]
            uu=[b[i]-a[i] for i in range(3)]; vv=[c[i]-a[i] for i in range(3)]
            nx=uu[1]*vv[2]-uu[2]*vv[1]
            if nx*side<0: t=(t[0],t[2],t[1])
            new_faces.append(list(t)); new_mats.append(mat)
# rear glass pane + liner over the cut opening (trapezoid, slight rake)
rear=[(-0.193,0.272,-0.556),(0.187,0.272,-0.556),(0.172,0.374,-0.552),(-0.178,0.374,-0.552)]
for layer,mat,dz in ((0,1,0.0),(1,4,0.012)):
    pts=[]
    for x,y,z in rear:
        pts.append(len(V)); V.append([x,y,z+dz])
    for t in [(pts[0],pts[1],pts[2]),(pts[0],pts[2],pts[3])]:
        a,b,c=[V[i] for i in t]
        uu=[b[i]-a[i] for i in range(3)]; vv=[c[i]-a[i] for i in range(3)]
        if uu[0]*vv[1]-uu[1]*vv[0]>0: t=(t[0],t[2],t[1])   # normal must face -z (rear)
        new_faces.append(list(t)); new_mats.append(mat)
print("glass+liner faces",len(new_faces))
all_faces=faces+new_faces; all_mats=mats+new_mats
# write vertices scaled
verts_node.props[0]=('d',(1,[coord*S for v in V for coord in v]))
# polygon index
pvi=[]
for f in all_faces:
    pvi+=f[:-1]+[~f[-1]]
idx_node.props[0]=('i',(1,pvi))
# normals: append per new polygon-vertex
norm_node=find('Normals'); normals=norm_node.props[0][1][1]
nidx_node=find('NormalsIndex'); nidx=list(kept_nidx)
for f in new_faces:
    a,b,c=[V[i] for i in f]
    uu=[b[i]-a[i] for i in range(3)]; vv=[c[i]-a[i] for i in range(3)]
    n=[uu[1]*vv[2]-uu[2]*vv[1],uu[2]*vv[0]-uu[0]*vv[2],uu[0]*vv[1]-uu[1]*vv[0]]
    l=math.sqrt(sum(x*x for x in n)) or 1; n=[x/l for x in n]
    base_n=len(normals)//3; normals+=n
    nidx+=[base_n]*3
norm_node.props[0]=('d',(1,normals)); nidx_node.props[0]=('i',(1,nidx))
# binormals/tangents direct per polygon vertex: append zeros-ish unit
geo0=find('Geometry')
geo0.children=[c for c in geo0.children if c.name not in ('LayerElementBinormal','LayerElementTangent')]
for c in geo0.children:
    if c.name=='Layer':
        c.children=[le for le in c.children if not any(pr[1] in ('LayerElementBinormal','LayerElementTangent') for ch in le.children for pr in ch.props)]
# UV append (0,0)
uv_node=find('UV'); uvs=uv_node.props[0][1][1]
uvidx_node=find('UVIndex'); uvidx=list(kept_uvidx)
base_uv=len(uvs)//2; uvs+=[0.0,0.0]; uvidx+=[base_uv]*(len(new_faces)*3)
uv_node.props[0]=('d',(1,uvs)); uvidx_node.props[0]=('i',(1,uvidx))
# material layer ByPolygon
lem=find('LayerElementMaterial')
for c in lem.children:
    if c.name=='MappingInformationType': c.props[0]=('S','ByPolygon')
    if c.name=='Materials': c.props[0]=('i',(1,all_mats))
# remove Edges (stale)
geo=find('Geometry'); geo.children=[c for c in geo.children if c.name!='Edges']
geo.props[1]=('S','mpv_car\x00\x01Geometry')
model=find('Model'); model.props[1]=('S','mpv_car\x00\x01Model')
for n in u.walk([model]):
    if n.name=='P' and n.props[0][1]=='Lcl Scaling':
        n.props[4]=('D',1.0); n.props[5]=('D',1.0); n.props[6]=('D',1.0)
# materials: rename existing, clone for new slots
objects=next(n for n in roots if n.name=='Objects')
mat_node=find('Material'); mat_node.props[1]=('S','Material_0\x00\x01Material')
model_id=model.props[0][1]
new_mat_ids=[]
for i,name in enumerate(['GlassTint','wheelspin_f_Material_0','wheelspin_r_Material_0','CockpitDark']):
    m=copy.deepcopy(mat_node); mid=900000001+i
    m.props[0]=('L',mid); m.props[1]=('S',name+'\x00\x01Material')
    objects.children.append(m); new_mat_ids.append(mid)
# strip textures/videos
objects.children=[c for c in objects.children if c.name not in ('Texture','Video')]
# connections: keep model/geometry/body, add new mats
conns=next(n for n in roots if n.name=='Connections')
keep=[]
for c in conns.children:
    vals=[pr[1] for pr in c.props]
    if vals[0]=='OO' and vals[2] in (0,model_id): keep.append(c)
conns.children=keep
for mid in new_mat_ids:
    conns.children.append(u.Node('C',[('S','OO'),('L',mid),('L',model_id)],[]))
# definitions counts
for n in u.walk(roots):
    if n.name=='ObjectType':
        t=n.props[0][1]
        for c in n.children:
            if c.name=='Count':
                if t=='Material': c.props[0]=('I',5)
                elif t in ('Texture','Video'): c.props[0]=('I',0)
out="/home/hatch/workspace/hunyuan-bayspeed-mpv/glass/mpv_car.fbx"
open(out,'wb').write(u.write(ver,roots,footer))
print("wrote",out)
# texture external 2048 + paintmask
tex=Image.open("/home/hatch/workspace/hunyuan-bayspeed-mpv/render/texture_pbr_20260108.jpeg").convert('RGB')
tex.resize((2048,2048),Image.LANCZOS).save("/home/hatch/workspace/hunyuan-bayspeed-mpv/glass/mpv_car_tex.jpg",quality=88)
small=tex.resize((1024,1024),Image.LANCZOS)
mask=Image.new('L',(1024,1024),0); mp=mask.load(); sp=small.load()
lum=[]; cnt=0
for y in range(1024):
    for x in range(1024):
        r,g,b=sp[x,y]
        if b>70 and b>r+35 and b>g+15 and r<120:
            mp[x,y]=255; cnt+=1; lum.append((0.2126*r+0.7152*g+0.0722*b)/255)
mask.save("/home/hatch/workspace/hunyuan-bayspeed-mpv/glass/mpv_car_paintmask.png")
print("paintmask coverage",cnt/1024/1024,"paintLum",sum(lum)/len(lum) if lum else 0)
