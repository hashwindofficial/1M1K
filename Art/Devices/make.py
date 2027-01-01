import bpy as b, math as m, os
from mathutils import Vector
b.ops.wm.read_factory_settings(use_empty=True)
s=b.context.scene
b.context.preferences.filepaths.save_version=0;s.render.engine='CYCLES';s.cycles.samples=16;s.cycles.use_denoising=True;s.cycles.max_bounces=3
s.render.film_transparent=True;s.render.resolution_x=s.render.resolution_y=480;s.render.resolution_percentage=100
s.world=b.data.worlds.new('Soft studio');s.world.color=(.32,)*3
s.view_settings.view_transform='AgX'
def mat(name,v,metal=0,glow=0):
 a=b.data.materials.new(name);a.use_nodes=True;p=a.node_tree.nodes.get('Principled BSDF')
 p.inputs['Base Color'].default_value=(v,v,v,1);p.inputs['Metallic'].default_value=metal;p.inputs['Roughness'].default_value=.35
 p.inputs['Emission Color'].default_value=(v,v,v,1);p.inputs['Emission Strength'].default_value=glow
 return a
black=mat('Obsidian',.014);grey=mat('Graphite',.074,.4);steel=mat('Brushed aluminium',.37,.68);white=mat('Porcelain',.78);light=mat('Light',.95,0,1.4);glass=mat('Panel',.004,.1);smoke=mat('Mist',.19,0,.4)
def mesh(n,v,f,a):
 d=b.data.meshes.new(n);d.from_pydata(v,[],f);d.update();o=b.data.objects.new(n,d);col.objects.link(o);d.materials.append(a);return o
def box(n,p,d,a,r=.04,ang=0):
 x,y,z=[t/2 for t in d];o=mesh(n,[(i*x,j*y,k*z) for k in [-1,1] for j in [-1,1] for i in [-1,1]],[(0,2,3,1),(4,5,7,6),(0,1,5,4),(2,6,7,3),(0,4,6,2),(1,3,7,5)],a);o.location=p;o.rotation_euler.z=ang
 if r:
  mod=o.modifiers.new('Soft edges','BEVEL');mod.width=min(r,x*.98,y*.98,z*.98);mod.segments=4;mod.harden_normals=True;o.modifiers.new('Normals','WEIGHTED_NORMAL')
 return o
def face(v,a,y=-.14):mesh('Screen print',[(x,y,z) for x,z in v],[tuple(range(len(v)))],a)
def mon(i):
 z=2.03;w=4.25;h=2.4
 box('Stand',(0,.26,1),(.42 if not i else .25,.26,1.9),[black,steel,grey][i],.09)
 if i==2:
  for sign in [-1,1]:box('V foot',(sign*.66,-.14,.09),(1.73,.22,.16),grey,.06,-sign*.54)
 else:box('Base',(0,.06,.103),(1.85+i*.5,1.27,.19),[grey,white][i],.09)
 box('Frame',(0,0,z),(4.54,.23,2.72),[grey,steel,black][i],.09)
 box('Display',(0,-.118,z),(4.31,.024,2.46),glass,.01)
 if i==0:
  for sign in [-1,1]:box('Side shield',(sign*2.28,-.36,z),(.095,.92,2.65),grey,.04,sign*.12)
 if i==1:box('Light strip',(0,-.145,.73),(3.96,.02,.035),light)
 for row in range(-5,6):
  for column in range(-10,11):
   x=column*.197;y=row*.197
   on=[abs(x-y*.75)<1.23 and (column-row+1)%4<2,.55<m.hypot(x,y)<1.05,abs(y-.46*m.sin(x*2))<.35][i]
   radius=.083 if on else .031
   face([(x+radius*m.cos(k*m.pi/8),z+y+radius*m.sin(k*m.pi/8)) for k in range(16)],light if on else grey)
 box('LED',(0,-.15,.733),(.26,.03,.047),light)
def mouse():
 for layer in range(2):
  v=[];f=[];N=64
  for k in range(25):
   t=k/24*m.pi/2
   for j in range(N):
    a=j*m.pi*2/N;y=m.sin(a)*m.cos(t);x=m.cos(a)*m.cos(t)*(1-.08*m.cos(5*y)-.09*y)
    v.append((x*1.04,2*y,.12+.21*layer+(.22 if not layer else 1.06)*m.sin(t)*(1-.42*y)))
    if k:
     q=k*N+j;u=k*N+(j+1)%N;f.append((q-N,u-N,u,q))
  o=mesh('Shell',v,f,white if layer else black)
  for p in o.data.polygons:p.use_smooth=True
 box('Click channel',(0,1.13,.65),(.065,1.43,.7),black)
 box('Wheel',(0,1.06,1.045),(.26,.59,.4),grey,.12)
 for j in range(6):box('Wheel ridge',(0,.86+.076*j,1.24),(.21,.028,.018),steel)
 for y in [-.16,.39]:box('Side key',(-.92,y,.61),(.18,.48,.2),black,.07)
def keys():
 box('Chassis',(0,0,0),(5.45,2.14,.31),steel,.13);box('Switch plate',(0,0,.165),(5.36,2.05,.06),black)
 for row in range(6):
  xs=[1]*13+[2] if row in (1,2) else [1.5]+[1]*12+[1.5] if row==3 else [2]+[1]*11+[2] if row==4 else [1.25]*3+[6.25]+[1]*5 if row==5 else [1]*15
  x=-2.62
  for j,w in enumerate(xs):
   a=white if (row,j) in [(2,2),(3,1),(3,2),(3,3),(0,0),(5,3)] else grey if row%2 else black
   box('Keycap',(x+w*.151, .84-row*.338,.31),(w*.302-.026,.292,.225),a,.046);x+=w*.302
  for j in range(2 if row<4 else 3):
   if row==4 and j!=1:continue
   box('Navigation',(1.94+j*.30,.84-row*.338,.30),(.27,.29,.21),grey if row<4 else white)
 box('Light bar',(2.52,.12,.24),(.08,.64,.055),light)
def aim(o,q):o.rotation_euler=(Vector(q)-o.location).to_track_quat('-Z','Y').to_euler()
for loc,power,size in [((-4,-4,7),900,5),((3,2,6),1250,4),((4,-5,2),270,4)]:
 b.ops.object.light_add(type='AREA',location=loc);o=b.context.object;o.data.energy=power;o.data.shape='DISK';o.data.size=size;aim(o,(0,0,1))
b.ops.object.camera_add();cam=b.context.object;s.camera=cam;cam.data.type='ORTHO'
lights=[(o,o.location.x) for o in s.objects if o.type=='LIGHT']
names=['Zowie','BenQ','ViewSonic','Mouse','Wooting']
for i,n in enumerate(names):
 for lamp,ox in lights:lamp.location.x=ox+i*7;lamp.keyframe_insert(data_path="location",frame=i+1)
 col=b.data.collections.new(n);s.collection.children.link(col)
 if i<3:mon(i)
 elif i==3:mouse()
 else:keys()
 for o in col.objects:o.location.x+=i*7
 center=(i*7,0,1.7 if i<3 else .6 if i==3 else .18)
 cam.location=Vector(center)+Vector((4,-11,4) if i<3 else (-5,-4,10) if i==3 else (3,-7,10));aim(cam,center)
 cam.data.ortho_scale=[5.66,5.28,5.28,4.7,6.12][i]
 for key in ['location','rotation_euler']:cam.keyframe_insert(data_path=key,frame=i+1)
 cam.data.keyframe_insert(data_path='ortho_scale',frame=i+1);s.timeline_markers.new(n,frame=i+1)
s.frame_start=1;s.frame_end=5;s.frame_set(1);s.render.filepath='//'
b.ops.wm.save_as_mainfile(filepath=os.path.abspath('1M1K-Devices.blend'))
for i,n in enumerate(names):
 s.frame_set(i+1);s.render.filepath=os.path.abspath(n+'.png');b.ops.render.render(write_still=True)


