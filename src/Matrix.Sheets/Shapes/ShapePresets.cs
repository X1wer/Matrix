// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Shapes;

/// <summary>
/// The table of the ready-made shapes, in a small language of its own (<see cref="ShapeGeometry"/> reads it). It is a text of the program and not a file
/// within it, so that nobody who draws or records a shape, a macro least of all, comes near anything that opens files.
/// </summary>
internal static class ShapePresets
{
    public const string Text = """
# How the ready-made shapes of drawings are drawn. A shape begins at the edge of the line with its name and its handles (adj…) as they are when a file says nothing.
#   name = expression    a measure; l t r b w h hc vc are the box, ss is its shorter side, ls the longer one, wd2 half of the width, hd4 a quarter of the height, ssd8…, cd4 a quarter of a turn, tcd4 three of them.
#   path [flags]: …      M x y, L x y, A width height start sweep (radii and angles), Q x y x y, C x y x y x y, Z. Flags: none (no filling), edgeless (no line), darker, darken, lighter, lighten; 5x5: counted in a box of that size.
#   text: l t r b        where its words stand; without it the whole box.
#   like other x|y|turn  another shape in a mirror, or with width and height changed over.
#   star, regular        points around a middle: number, share of the inner ones, stretch across, stretch down.
#   gear                 a wheel: how many teeth, where the first one stands, how high they are, how much narrower at the top.
#   round                an arrow that bends around: which way (1, -1, 2: both), and its five handles.
#   sites: x y x y …     where lines can be tied to it, in the order files count them; @1: the first outer point of a star. In a "like" the places are those of the other shape.
# Angles are in 60,000ths of a degree. Each shape was held against the drawing Excel makes of it (ShapeExcelTests).
rect
 path: M l t L r t L r b L l b Z
line
 path none: M l t L r b
lineInv
 path none: M l b L r t
straightConnector1
 path none: M l t L r b
bentConnector2
 path none: M l t L r t L r b
bentConnector3 adj1=50000
 x1 = w*adj1/100000
 path none: M l t L x1 t L x1 b L r b
bentConnector4 adj1=50000 adj2=50000
 x1 = w*adj1/100000
 y2 = h*adj2/100000
 path none: M l t L x1 t L x1 y2 L r y2 L r b
bentConnector5 adj1=50000 adj2=50000 adj3=50000
 x1 = w*adj1/100000
 x3 = w*adj3/100000
 y2 = h*adj2/100000
 path none: M l t L x1 t L x1 y2 L x3 y2 L x3 b L r b
curvedConnector2
 path none: M l t C wd2 t r hd2 r b
curvedConnector3 adj1=50000
 x2 = w*adj1/100000
 x1 = x2/2
 x3 = (r+x2)/2
 path none: M l t C x1 t x2 hd4 x2 vc C x2 h*3/4 x3 b r b
curvedConnector4 adj1=50000 adj2=50000
 x2 = w*adj1/100000
 x1 = x2/2
 x3 = (r+x2)/2
 x4 = (x2+x3)/2
 x5 = (x3+r)/2
 y4 = h*adj2/100000
 y1 = y4/2
 y2 = y1/2
 y3 = (y1+y4)/2
 y5 = (b+y4)/2
 path none: M l t C x1 t x2 y2 x2 y1 C x2 y3 x4 y4 x3 y4 C x5 y4 r y5 r b
curvedConnector5 adj1=50000 adj2=50000 adj3=50000
 x3 = w*adj1/100000
 x6 = w*adj3/100000
 x1 = (x3+x6)/2
 x2 = x3/2
 x4 = (x3+x1)/2
 x5 = (x6+x1)/2
 x7 = (x6+r)/2
 y4 = h*adj2/100000
 y1 = y4/2
 y2 = y1/2
 y3 = (y1+y4)/2
 y5 = (b+y4)/2
 y6 = (y5+y4)/2
 y7 = (y5+b)/2
 path none: M l t C x2 t x3 y2 x3 y1 C x3 y3 x4 y4 x1 y4 C x5 y4 x6 y6 x6 y5 C x6 y7 x7 b r b
parallelogram adj=25000
 m = 100000*w/ss
 a = pin(0,adj,m)
 x1 = ss*a/200000
 x2 = ss*a/100000
 q = (1+5*a/m)/12
 path: M l b L x2 t L r t L r-x2 b Z
 text: q*w q*h r-q*w b-q*h
 sites: hc t hc+x1 t r-x1 vc hc-x1 b hc b x1 vc
trapezoid adj=25000
 m = 50000*w/ss
 a = pin(0,adj,m)
 x2 = ss*a/100000
 il = w/3*a/m
 path: M l b L x2 t L r-x2 t L r b Z
 text: il h/3*a/m r-il b
 sites: hc t x2/2 vc hc b r-x2/2 vc
nonIsoscelesTrapezoid adj1=25000 adj2=25000
 m = 50000*w/ss
 a1 = pin(0,adj1,m)
 a2 = pin(0,adj2,m)
 path: M l b L ss*a1/100000 t L r-ss*a2/100000 t L r b Z
 text: w/3*a1/m h/3*max(a1,a2)/m r-w/3*a2/m b
 sites: (r+r-ss*a2/100000)/2 vc hc b (l+ss*a1/100000)/2 vc hc t
diamond
 path: M l vc L hc t L r vc L hc b Z
 text: wd4 hd4 w*3/4 h*3/4
roundRect adj=16667
 x1 = ss*pin(0,adj,50000)/100000
 il = x1*29289/100000
 path: M l x1 A x1 x1 cd2 cd4 L r-x1 t A x1 x1 tcd4 cd4 L r b-x1 A x1 x1 0 cd4 L x1 b A x1 x1 cd4 cd4 Z
 text: il il r-il b-il
octagon adj=29289
 x1 = ss*pin(0,adj,50000)/100000
 path: M l x1 L x1 t L r-x1 t L r x1 L r b-x1 L r-x1 b L x1 b L l b-x1 Z
 text: x1/2 x1/2 r-x1/2 b-x1/2
 sites: r x1 r b-x1 r-x1 b x1 b l b-x1 l x1 x1 t r-x1 t
triangle adj=50000
 a = pin(0,adj,100000)
 x1 = w*a/200000
 path: M l b L w*a/100000 t L r b Z
 text: x1 vc x1+wd2 b
 sites: w*a/100000 t x1 vc l b w*a/100000 b r b x1+wd2 vc
rtTriangle
 path: M l b L l t L r b Z
 text: w/12 h*7/12 w*7/12 h*11/12
 sites: l t l vc l b hc b r b hc vc
ellipse
 ix = cos(wd2,cd8)
 iy = sin(hd2,cd8)
 path: M l vc A wd2 hd2 cd2 cd4 A wd2 hd2 tcd4 cd4 A wd2 hd2 0 cd4 A wd2 hd2 cd4 cd4 Z
 text: hc-ix vc-iy hc+ix vc+iy
 sites: hc t hc-ix vc-iy l vc hc-ix vc+iy hc b hc+ix vc+iy r vc hc+ix vc-iy
hexagon adj=25000 vf=115470
 m = 50000*w/ss
 a = pin(0,adj,m)
 x1 = ss*a/100000
 dy = sin(hd2*vf/100000,3600000)
 q2 = a-m/2
 q8 = if(q2,3,2)+(a+if(q2,0-m/2,0))/(0-m/2)*if(q2,4,2)*(0-1)
 path: M l vc L x1 vc-dy L r-x1 vc-dy L r vc L r-x1 vc+dy L x1 vc+dy Z
 text: w*q8/24 h*q8/24 r-w*q8/24 b-h*q8/24
 sites: r vc r-x1 vc+dy x1 vc+dy l vc x1 vc-dy r-x1 vc-dy
plus adj=25000
 x1 = ss*pin(0,adj,50000)/100000
 d = w-h
 path: M l x1 L x1 x1 L x1 t L r-x1 t L r-x1 x1 L r x1 L r b-x1 L r-x1 b-x1 L r-x1 b L x1 b L x1 b-x1 L l b-x1 Z
 text: if(d,l,x1) if(d,x1,t) if(d,r,r-x1) if(d,b-x1,b)
pentagon hf=105146 vf=110557
 regular: 5 hf vf
 text: hc-cos(wd2*hf/100000,18360000) t+hd4 hc+cos(wd2*hf/100000,18360000) b
 sites: @0 @4 @3 hc b @2 @1
heptagon hf=102572 vf=105210
 regular: 7 hf vf
 text: w/10 h/5 w*9/10 h*4/5
 sites: @1 @2 @3 @4 @5 @6 @0
decagon vf=105146
 dy1 = sin(hd2*vf/100000,2160000)
 dy2 = sin(hd2*vf/100000,4320000)
 dx1 = cos(wd2,2160000)
 dx2 = cos(wd2,4320000)
 path: M l vc L hc-dx1 vc-dy1 L hc-dx2 vc-dy2 L hc+dx2 vc-dy2 L hc+dx1 vc-dy1 L r vc L hc+dx1 vc+dy1 L hc+dx2 vc+dy2 L hc-dx2 vc+dy2 L hc-dx1 vc+dy1 Z
 text: hc-dx1 vc-dy1 hc+dx1 vc+dy1
 sites: hc+dx1 vc-dy1 r vc hc+dx1 vc+dy1 hc+dx2 vc+dy2 hc-dx2 vc+dy2 hc-dx1 vc+dy1 l vc hc-dx1 vc-dy1 hc-dx2 vc-dy2 hc+dx2 vc-dy2
dodecagon
 x1 = w*2894/21600
 x2 = w*7906/21600
 y1 = h*2894/21600
 y2 = h*7906/21600
 path: M l y2 L x1 y1 L x2 t L r-x2 t L r-x1 y1 L r y2 L r b-y2 L r-x1 b-y1 L r-x2 b L x2 b L x1 b-y1 L l b-y2 Z
 text: x1 y1 r-x1 b-y1
 sites: r-x1 y1 r y2 r b-y2 r-x1 b-y1 r-x2 b x2 b x1 b-y1 l b-y2 l y2 x1 y1 x2 t r-x2 t
can adj=25000
 y1 = ss*pin(0,adj,50000*h/ss)/200000
 y3 = b-y1
 path edgeless: M l y1 A wd2 y1 cd2 -cd2 L r y3 A wd2 y1 0 cd2 Z
 path edgeless lighten: M l y1 A wd2 y1 cd2 cd2 A wd2 y1 0 cd2 Z
 path none: M r y1 A wd2 y1 0 cd2 A wd2 y1 cd2 cd2 L r y3 A wd2 y1 0 cd2 L l y1
 text: l y1+y1 r y3
 sites: hc y1+y1 hc t l vc hc b r vc
cube adj=25000
 y1 = ss*pin(0,adj,100000)/100000
 y4 = b-y1
 x4 = r-y1
 path edgeless: M l y1 L x4 y1 L x4 b L l b Z
 path edgeless darker: M x4 y1 L r t L r y4 L x4 b Z
 path edgeless lighter: M l y1 L y1 t L r t L x4 y1 Z
 path none: M l y1 L y1 t L r t L r y4 L x4 b L l b Z M l y1 L x4 y1 L r t M x4 y1 L x4 b
 text: l y1 x4 b
 sites: r-x4/2 t x4/2 y1 l b-y4/2 x4/2 b x4 b-y4/2 r y4/2
bevel adj=12500
 x1 = ss*pin(0,adj,50000)/100000
 x2 = r-x1
 y2 = b-x1
 path edgeless: M x1 x1 L x2 x1 L x2 y2 L x1 y2 Z
 path edgeless lighter: M l t L r t L x2 x1 L x1 x1 Z
 path edgeless darker: M l b L x1 y2 L x2 y2 L r b Z
 path edgeless lighten: M l t L x1 x1 L x1 y2 L l b Z
 path edgeless darken: M r t L r b L x2 y2 L x2 x1 Z
 path none: M l t L r t L r b L l b Z M x1 x1 L x2 x1 L x2 y2 L x1 y2 Z M l t L x1 x1 M l b L x1 y2 M r t L x2 x1 M r b L x2 y2
 text: x1 x1 x2 y2
 sites: r vc x2 vc hc b hc y2 l vc x1 vc hc t hc x1
foldedCorner adj=16667
 dy2 = ss*pin(0,adj,50000)/100000
 dy1 = dy2/5
 x1 = r-dy2
 x2 = x1+dy1
 y2 = b-dy2
 y1 = y2+dy1
 path edgeless: M l t L r t L r y2 L x1 b L l b Z
 path edgeless darker: M x1 b L x2 y1 L r y2 Z
 path none: M x1 b L x2 y1 L r y2 L x1 b L l b L l t L r t L r y2
 text: l t r y2
smileyFace adj=4653
 a = pin(-4653,adj,4653)
 ix = cos(wd2,cd8)
 iy = sin(hd2,cd8)
 y3 = h*16515/21600
 dy2 = h*a/100000
 wR = w*1125/21600
 hR = h*1125/21600
 y1 = h*7570/21600
 path edgeless: M l vc A wd2 hd2 cd2 cd2 A wd2 hd2 0 cd2 Z
 path darker: M w*6215/21600 y1 A wR hR cd2 cd2 A wR hR 0 cd2 Z M w*13135/21600 y1 A wR hR cd2 cd2 A wR hR 0 cd2 Z
 path none: M w*4969/21600 y3-dy2 Q hc y3+dy2+h*a/50000 w*16640/21600 y3-dy2
 path none: M l vc A wd2 hd2 cd2 cd2 A wd2 hd2 0 cd2 Z
 text: hc-ix vc-iy hc+ix vc+iy
 sites: hc t hc-ix vc-iy l vc hc-ix vc+iy hc b hc+ix vc+iy r vc hc+ix vc-iy
donut adj=25000
 dr = ss*pin(0,adj,50000)/100000
 iw = wd2-dr
 ih = hd2-dr
 ix = cos(wd2,cd8)
 iy = sin(hd2,cd8)
 path: M l vc A wd2 hd2 cd2 cd2 A wd2 hd2 0 cd2 Z M dr vc A iw ih cd2 -cd2 A iw ih 0 -cd2 Z
 text: hc-ix vc-iy hc+ix vc+iy
 sites: hc t hc-ix vc-iy l vc hc-ix vc+iy hc b hc+ix vc+iy r vc hc+ix vc-iy
noSmoking adj=18750
 dr = ss*pin(0,adj,50000)/100000
 iw = wd2-dr
 ih = hd2-dr
 ang = at2(w,h)
 n = iw*ih/mod(cos(ih,ang),sin(iw,ang),0)
 dang = at2(n,dr/2)
 sw = dang+dang-cd2
 s1 = ang-dang
 s2 = s1-cd2
 n1 = iw*ih/mod(cos(ih,s1),sin(iw,s1),0)
 dx = cos(n1,s1)
 dy = sin(n1,s1)
 ix = cos(wd2,cd8)
 iy = sin(hd2,cd8)
 path: M l vc A wd2 hd2 cd2 cd2 A wd2 hd2 0 cd2 Z M hc+dx vc+dy A iw ih s1 sw Z M hc-dx vc-dy A iw ih s2 sw Z
 text: hc-ix vc-iy hc+ix vc+iy
 sites: hc t hc-ix vc-iy l vc hc-ix vc+iy hc b hc+ix vc+iy r vc hc+ix vc-iy
blockArc adj1=10800000 adj2=0 adj3=25000
 s = pin(0,adj1,21599999)
 e = pin(0,adj2,21599999)
 dr = ss*pin(0,adj3,50000)/100000
 d = e-s
 sw = if(d,d,d+cd)
 iw = wd2-dr
 ih = hd2-dr
 x1 = hc+cat2(wd2,cos(hd2,s),sin(wd2,s))
 y1 = vc+sat2(hd2,cos(hd2,s),sin(wd2,s))
 x2 = hc+cat2(iw,cos(ih,e),sin(iw,e))
 y2 = vc+sat2(ih,cos(ih,e),sin(iw,e))
 path: M x1 y1 A wd2 hd2 s sw L x2 y2 A iw ih e -sw Z
 sites: hc+cat2(wd2-dr/2,cos(hd2-dr/2,s),sin(wd2-dr/2,s)) vc+sat2(hd2-dr/2,cos(hd2-dr/2,s),sin(wd2-dr/2,s)) hc+cat2(wd2-dr/2,cos(hd2-dr/2,e),sin(wd2-dr/2,e)) vc+sat2(hd2-dr/2,cos(hd2-dr/2,e),sin(wd2-dr/2,e)) hc vc
heart
 x1 = hc-w*49/48
 x2 = hc-w*10/48
 y1 = t-h/3
 path: M hc hd4 C hc+w*10/48 y1 hc+w*49/48 hd4 hc b C x1 hd4 x2 y1 hc hd4 Z
 text: w/6 hd4 w*5/6 h*2/3
 sites: hc hd4 hc b
lightningBolt
 path 21600x21600: M 8472 0 L 12860 6080 L 11050 6797 L 16577 12007 L 14767 12877 L 21600 21600 L 10012 14915 L 12222 13987 L 5022 9705 L 7602 8382 L 0 3890 Z
 text: w*8757/21600 h*7437/21600 w*13917/21600 h*14277/21600
 sites: w*0.39222 t l h*0.18009 w*0.23250 h*0.44931 w*0.46352 h*0.69051 r b w*0.76745 h*0.55588 w*0.59537 h*0.28148
sun adj=25000
 a = pin(12500,adj,46875)
 g0 = 50000-a
 g1 = g0*30274/32768
 g2 = g0*12540/32768
 g10 = (50000-g1)*3/4
 g11 = (50000-g2)*3/4
 g12 = g10+3662
 g13 = g11+3662
 g14 = g11+12500
 g7 = g0*23170/32768
 ox1 = w*18436/21600
 oy1 = h*3163/21600
 ox2 = w*3163/21600
 oy2 = h*18436/21600
 p = w/100000
 q = h/100000
 path: M r vc L r-p*g10 b-q*g14 L r-p*g10 q*g14 Z M ox1 oy1 L r-p*g12 q*g13 L r-p*g13 q*g12 Z M hc t L r-p*g14 q*g10 L p*g14 q*g10 Z M ox2 oy1 L p*g13 q*g12 L p*g12 q*g13 Z M l vc L p*g10 q*g14 L p*g10 b-q*g14 Z M ox2 oy2 L p*g12 b-q*g13 L p*g13 b-q*g12 Z M hc b L p*g14 b-q*g10 L r-p*g14 b-q*g10 Z M ox1 oy2 L r-p*g13 b-q*g12 L r-p*g12 b-q*g13 Z M p*a vc A p*g0 q*g0 cd2 cd2 A p*g0 q*g0 0 cd2 Z
 text: hc-p*g7 vc-q*g7 hc+p*g7 vc+q*g7
moon adj=50000
 a = pin(0,adj,87500)
 g0 = ss*a/100000
 g1 = ss-g0
 g5 = (ss*ss*2-g0*g0)/g1
 g8 = g5/2-g0
 dy = g8*hd2/ss
 gx = g0*w/ss
 rx = (g5-g0)*w/ss/2-gx/2
 dx = w-gx-rx
 s = at2(dx,0-hd2)
 g12 = g0*9598/32768
 y5 = sqrt(ss*ss-(ss-g12)*(ss-g12))*hd2/ss
 path: M r b A w hd2 cd4 cd2 A rx dy s 0-cd-s-s Z
 text: g12*w/ss vc-y5 gx vc+y5
 sites: r t l vc r b gx vc
arc adj1=16200000 adj2=0
 s = pin(0,adj1,21599999)
 e = pin(0,adj2,21599999)
 d = e-s
 sw = if(d,d,d+cd)
 x1 = hc+cat2(wd2,cos(hd2,s),sin(wd2,s))
 y1 = vc+sat2(hd2,cos(hd2,s),sin(wd2,s))
 path edgeless: M x1 y1 A wd2 hd2 s sw L hc vc Z
 path none: M x1 y1 A wd2 hd2 s sw
 x2 = hc+cat2(wd2,cos(hd2,e),sin(wd2,e))
 y2 = vc+sat2(hd2,cos(hd2,e),sin(wd2,e))
 qb = if(cd4-s,cd4-s,cd+cd4-s)
 ql = if(cd2-s,cd2-s,cd+cd2-s)
 qt = if(tcd4-s,tcd4-s,cd+tcd4-s)
 tl = if(sw-ql,l,min(x1,x2))
 tt = if(sw-qt,t,min(y1,y2))
 tr = if(sw-cd+s,r,max(x1,x2))
 tb = if(sw-qb,b,max(y1,y2))
 text: tl tt tr tb
 sites: x1 y1 hc vc x2 y2
pie adj1=0 adj2=16200000
 s = pin(0,adj1,21599999)
 e = pin(0,adj2,21599999)
 d = e-s
 sw = if(d,d,d+cd)
 ix = cos(wd2,cd8)
 iy = sin(hd2,cd8)
 path: M hc+cat2(wd2,cos(hd2,s),sin(wd2,s)) vc+sat2(hd2,cos(hd2,s),sin(wd2,s)) A wd2 hd2 s sw L hc vc Z
 text: hc-ix vc-iy hc+ix vc+iy
 sites: r vc hc b l vc hc t
chord adj1=2700000 adj2=16200000
 s = pin(0,adj1,21599999)
 e = pin(0,adj2,21599999)
 d = e-s
 sw = if(d,d,d+cd)
 ix = cos(wd2,cd8)
 iy = sin(hd2,cd8)
 path: M hc+cat2(wd2,cos(hd2,s),sin(wd2,s)) vc+sat2(hd2,cos(hd2,s),sin(wd2,s)) A wd2 hd2 s sw Z
 text: hc-ix vc-iy hc+ix vc+iy
 sites: hc+cat2(wd2,cos(hd2,s),sin(wd2,s)) vc+sat2(hd2,cos(hd2,s),sin(wd2,s)) hc+cat2(wd2,cos(hd2,e),sin(wd2,e)) vc+sat2(hd2,cos(hd2,e),sin(wd2,e)) (hc+cat2(wd2,cos(hd2,s),sin(wd2,s))+hc+cat2(wd2,cos(hd2,e),sin(wd2,e)))/2 (vc+sat2(hd2,cos(hd2,s),sin(wd2,s))+vc+sat2(hd2,cos(hd2,e),sin(wd2,e)))/2
pieWedge
 path: M l b A w h cd2 cd4 L r b Z
 text: r-cos(w,cd8) b-sin(h,cd8) r b
 sites: r vc hc b
teardrop adj=100000
 a = pin(0,adj,200000)
 x1 = hc+cos(wd2*sqrt(2)*a/100000,cd8)
 y1 = vc-sin(hd2*sqrt(2)*a/100000,cd8)
 ix = cos(wd2,cd8)
 iy = sin(hd2,cd8)
 path: M l vc A wd2 hd2 cd2 cd4 Q (hc+x1)/2 t x1 y1 Q r (vc+y1)/2 r vc A wd2 hd2 0 cd4 A wd2 hd2 cd4 cd4 Z
 text: hc-ix vc-iy hc+ix vc+iy
 sites: r vc hc+ix vc+iy hc b hc-ix vc+iy l vc hc-ix vc-iy hc t x1 y1
bracketPair adj=16667
 x1 = ss*pin(0,adj,50000)/100000
 il = x1*29289/100000
 path edgeless: M l x1 A x1 x1 cd2 cd4 L r-x1 t A x1 x1 tcd4 cd4 L r b-x1 A x1 x1 0 cd4 L x1 b A x1 x1 cd4 cd4 Z
 path none: M x1 b A x1 x1 cd4 cd4 L l x1 A x1 x1 cd2 cd4 M r-x1 t A x1 x1 tcd4 cd4 L r b-x1 A x1 x1 0 cd4
 text: il il r-il b-il
bracePair adj=8333
 a = pin(0,adj,25000)
 x1 = ss*a/100000
 x2 = ss*a/50000
 x3 = r-x2
 x4 = r-x1
 y2 = vc-x1
 y3 = vc+x1
 y4 = b-x1
 il = x1*29289/100000
 path edgeless: M x2 b A x1 x1 cd4 cd4 L x1 y3 A x1 x1 0 -cd4 A x1 x1 cd4 -cd4 L x1 x1 A x1 x1 cd2 cd4 L x3 t A x1 x1 tcd4 cd4 L x4 y2 A x1 x1 cd2 -cd4 A x1 x1 tcd4 -cd4 L x4 y4 A x1 x1 0 cd4 Z
 path none: M x2 b A x1 x1 cd4 cd4 L x1 y3 A x1 x1 0 -cd4 A x1 x1 cd4 -cd4 L x1 x1 A x1 x1 cd2 cd4 M x3 t A x1 x1 tcd4 cd4 L x4 y2 A x1 x1 cd2 -cd4 A x1 x1 tcd4 -cd4 L x4 y4 A x1 x1 0 cd4
 text: x1+il il r-x1-il b-il
plaque adj=16667
 x1 = ss*pin(0,adj,50000)/100000
 il = x1*70711/100000
 path: M l x1 A x1 x1 cd4 -cd4 L r-x1 t A x1 x1 cd2 -cd4 L r b-x1 A x1 x1 tcd4 -cd4 L x1 b A x1 x1 0 -cd4 Z
 text: il il r-il b-il
leftBracket adj=8333
 y1 = ss*pin(0,adj,50000*h/ss)/100000
 iy = y1-sin(y1,cd8)
 path edgeless: M r b A w y1 cd4 cd4 L l y1 A w y1 cd2 cd4 Z
 path none: M r b A w y1 cd4 cd4 L l y1 A w y1 cd2 cd4
 text: r-cos(w,cd8) iy r b-iy
 sites: r t l vc r b
rightBracket adj=8333
 y1 = ss*pin(0,adj,50000*h/ss)/100000
 iy = y1-sin(y1,cd8)
 path edgeless: M l t A w y1 tcd4 cd4 L r b-y1 A w y1 0 cd4 Z
 path none: M l t A w y1 tcd4 cd4 L r b-y1 A w y1 0 cd4
 text: l iy cos(w,cd8) b-iy
 sites: l t l b r vc
leftBrace adj1=8333 adj2=50000
 a2 = pin(0,adj2,100000)
 y1 = ss*pin(0,adj1,min(100000-a2,a2)/2*h/ss)/100000
 y3 = h*a2/100000
 y4 = y3+y1
 iy = y1-sin(y1,cd8)
 path edgeless: M r b A wd2 y1 cd4 cd4 L hc y4 A wd2 y1 0 -cd4 A wd2 y1 cd4 -cd4 L hc y1 A wd2 y1 cd2 cd4 Z
 path none: M r b A wd2 y1 cd4 cd4 L hc y4 A wd2 y1 0 -cd4 A wd2 y1 cd4 -cd4 L hc y1 A wd2 y1 cd2 cd4
 text: r-cos(wd2,cd8) iy r b-iy
 sites: r t l y3 r b
rightBrace adj1=8333 adj2=50000
 a2 = pin(0,adj2,100000)
 y1 = ss*pin(0,adj1,min(100000-a2,a2)/2*h/ss)/100000
 y3 = h*a2/100000
 y2 = y3-y1
 y4 = b-y1
 iy = y1-sin(y1,cd8)
 path edgeless: M l t A wd2 y1 tcd4 cd4 L hc y2 A wd2 y1 cd2 -cd4 A wd2 y1 tcd4 -cd4 L hc y4 A wd2 y1 0 cd4 Z
 path none: M l t A wd2 y1 tcd4 cd4 L hc y2 A wd2 y1 cd2 -cd4 A wd2 y1 tcd4 -cd4 L hc y4 A wd2 y1 0 cd4
 text: l iy cos(wd2,cd8) b-iy
 sites: l t r y3 l b
rightArrow adj1=50000 adj2=50000
 dx1 = ss*pin(0,adj2,100000*w/ss)/100000
 x1 = r-dx1
 dy1 = h*pin(0,adj1,100000)/200000
 y1 = vc-dy1
 y2 = vc+dy1
 path: M l y1 L x1 y1 L x1 t L r vc L x1 b L x1 y2 L l y2 Z
 text: l y1 x1+y1*dx1/hd2 y2
 sites: x1 t l vc x1 b r vc
leftArrow adj1=50000 adj2=50000
 like rightArrow x
 sites: x1 t r vc x1 b l vc
upArrow adj1=50000 adj2=50000
 dy2 = ss*pin(0,adj2,100000*h/ss)/100000
 x1 = hc-w*pin(0,adj1,100000)/200000
 x2 = r-x1
 path: M l dy2 L hc t L r dy2 L x2 dy2 L x2 b L x1 b L x1 dy2 Z
 text: x1 dy2-x1*dy2/wd2 x2 b
 sites: hc t l dy2 hc b r dy2
downArrow adj1=50000 adj2=50000
 like upArrow y
 sites: hc b l dy2 hc t r dy2
leftRightArrow adj1=50000 adj2=50000
 x2 = ss*pin(0,adj2,50000*w/ss)/100000
 x3 = r-x2
 dy = h*pin(0,adj1,100000)/200000
 y1 = vc-dy
 y2 = vc+dy
 dx1 = y1*x2/hd2
 path: M l vc L x2 t L x2 y1 L x3 y1 L x3 t L r vc L x3 b L x3 y2 L x2 y2 L x2 b Z
 text: x2-dx1 y1 x3+dx1 y2
 sites: x3 t hc y1 x2 t l vc x2 b hc y2 x3 b r vc
upDownArrow adj1=50000 adj2=50000
 y2 = ss*pin(0,adj2,50000*h/ss)/100000
 y3 = b-y2
 dx = w*pin(0,adj1,100000)/200000
 x1 = hc-dx
 x2 = hc+dx
 dy1 = x1*y2/wd2
 path: M l y2 L hc t L r y2 L x2 y2 L x2 y3 L r y3 L hc b L l y3 L x1 y3 L x1 y2 Z
 text: x1 y2-dy1 x2 y3+dy1
 sites: hc t l y2 x1 vc l y3 hc b r y3 x2 vc r y2
quadArrow adj1=22500 adj2=22500 adj3=22500
 a2 = pin(0,adj2,50000)
 a1 = pin(0,adj1,a2*2)
 x1 = ss*pin(0,adj3,50000-a2)/100000
 d2 = ss*a2/100000
 d3 = ss*a1/200000
 x2 = hc-d2
 x5 = hc+d2
 x3 = hc-d3
 x4 = hc+d3
 y2 = vc-d2
 y5 = vc+d2
 y3 = vc-d3
 y4 = vc+d3
 x6 = r-x1
 y6 = b-x1
 il = d3*x1/d2
 path: M l vc L x1 y2 L x1 y3 L x3 y3 L x3 x1 L x2 x1 L hc t L x5 x1 L x4 x1 L x4 y3 L x6 y3 L x6 y2 L r vc L x6 y5 L x6 y4 L x4 y4 L x4 y6 L x5 y6 L hc b L x2 y6 L x3 y6 L x3 y4 L x1 y4 L x1 y5 Z
 text: il y3 r-il y4
leftRightUpArrow adj1=25000 adj2=25000 adj3=25000
 a2 = pin(0,adj2,50000)
 a1 = pin(0,adj1,a2*2)
 x1 = ss*pin(0,adj3,50000-a2)/100000
 d2 = ss*a2/100000
 d3 = ss*a1/200000
 x2 = hc-d2
 x5 = hc+d2
 x3 = hc-d3
 x4 = hc+d3
 x6 = r-x1
 y2 = b-d2-d2
 y4 = b-d2
 y3 = y4-d3
 y5 = y4+d3
 il = d3*x1/d2
 path: M l y4 L x1 y2 L x1 y3 L x3 y3 L x3 x1 L x2 x1 L hc t L x5 x1 L x4 x1 L x4 y3 L x6 y3 L x6 y2 L r y4 L x6 b L x6 y5 L x1 y5 L x1 b Z
 text: il y3 r-il y5
 sites: hc t l y4 hc y5 r y4
leftUpArrow adj1=25000 adj2=25000 adj3=25000
 a2 = pin(0,adj2,50000)
 a1 = pin(0,adj1,a2*2)
 x1 = ss*pin(0,adj3,100000-a2*2)/100000
 d2 = ss*a2/50000
 d4 = ss*a2/100000
 d3 = ss*a1/200000
 x2 = r-d2
 y2 = b-d2
 x4 = r-d4
 y4 = b-d4
 x3 = x4-d3
 x5 = x4+d3
 y3 = y4-d3
 y5 = y4+d3
 path: M l y4 L x1 y2 L x1 y3 L x3 y3 L x3 x1 L x2 x1 L x4 t L r x1 L x5 x1 L x5 y5 L x1 y5 L x1 b Z
 text: d3*x1/d4 y3 x4 y5
 sites: x4 t x2 x1 x1 y2 l y4 x1 b r-x5/2 y5 x5 b-y5/2 r x1
bentUpArrow adj1=25000 adj2=25000 adj3=25000
 a1 = pin(0,adj1,50000)
 a2 = pin(0,adj2,50000)
 y1 = ss*pin(0,adj3,50000)/100000
 x1 = r-ss*a2/50000
 x3 = r-ss*a2/100000
 d2 = ss*a1/200000
 x2 = x3-d2
 x4 = x3+d2
 y2 = b-ss*a1/100000
 path: M l y2 L x2 y2 L x2 y1 L x1 y1 L x3 t L r y1 L x4 y1 L x4 b L l b Z
 text: l y2 x4 b
 sites: x3 t x1 y1 l b-y1/2 x4/2 b x4 vc+d2 r y1
bentArrow adj1=25000 adj2=25000 adj3=25000 adj4=43750
 a2 = pin(0,adj2,50000)
 a1 = pin(0,adj1,a2*2)
 th = ss*a1/100000
 aw2 = ss*a2/100000
 dh2 = aw2-th/2
 ah = ss*pin(0,adj3,50000)/100000
 x4 = r-ah
 bs = min(x4,b-dh2)
 bd = ss*pin(0,adj4,100000*bs/ss)/100000
 bd2 = max(bd-th,0)
 x3 = th+bd2
 y3 = dh2+th
 y5 = dh2+bd
 path: M l b L l y5 A bd bd cd2 cd4 L x4 dh2 L x4 t L r aw2 L x4 aw2*2 L x4 y3 L x3 y3 A bd2 bd2 tcd4 -cd4 L th b Z
 sites: x4 t x4 aw2*2 dh2 b r aw2
uturnArrow adj1=25000 adj2=25000 adj3=25000 adj4=43750 adj5=75000
 a2 = pin(0,adj2,25000)
 a1 = pin(0,adj1,a2*2)
 a3 = pin(0,adj3,(100000-a2*ss/h)*h/ss)
 a5 = pin((a3+a1)*ss/h,adj5,100000)
 th = ss*a1/100000
 aw2 = ss*a2/100000
 dh2 = aw2-th/2
 y5 = h*a5/100000
 y4 = y5-ss*a3/100000
 x9 = r-dh2
 bs = min(x9/2,y4)
 bd = ss*pin(0,adj4,bs*100000/ss)/100000
 bd2 = max(bd-th,0)
 x3 = th+bd2
 x8 = r-aw2
 x6 = x8-aw2
 x7 = x6+dh2
 path: M l b L l bd A bd bd cd2 cd4 L x9-bd t A bd bd tcd4 cd4 L x9 y4 L r y4 L x8 y5 L x6 y4 L x7 y4 L x7 x3 A bd2 bd2 0 -cd4 L x3 th A bd2 bd2 tcd4 -cd4 L th b Z
 sites: x6 y4 x8 y5 r y4 x9/2 t th/2 b
curvedRightArrow adj1=25000 adj2=50000 adj3=25000
 a2 = pin(0,adj2,50000*h/ss)
 th = ss*pin(0,adj1,a2)/100000
 aw = ss*a2/100000
 hR = hd2-(th+aw)/4
 q7 = hR*2
 idx = sqrt(q7*q7-th*th)*w/q7
 ah = ss*pin(0,adj3,100000*idx/ss)/100000
 y3 = hR+th
 dy = sqrt(w*w-ah*ah)*hR/w
 y5 = hR+dy
 y7 = y3+dy
 dh = (aw-th)/2
 y6 = b-aw/2
 x1 = r-ah
 sw = at2(ah,dy)
 iy = (hR+y3)/2
 dang = at2(idx,th/2)
 path edgeless: M l hR A w hR cd2 0-sw L x1 y5-dh L r y6 L x1 y7+dh L x1 y7 A w hR cd2-sw sw Z
 path edgeless darker: M r th A w hR tcd4 dang-cd4 A w hR cd2-dang cd4+dang Z
 path none: M l hR A w hR cd2 0-sw L x1 y5-dh L r y6 L x1 y7+dh L x1 y7 A w hR cd2-sw sw L l hR A w hR cd2 cd4 L r th A w hR tcd4 dang-cd4
 sites: l b-y3 x1 y7+dh r y6 x1 y5-dh r th/2
curvedLeftArrow adj1=25000 adj2=50000 adj3=25000
 a2 = pin(0,adj2,50000*h/ss)
 th = ss*pin(0,adj1,a2)/100000
 aw = ss*a2/100000
 hR = hd2-(th+aw)/4
 q7 = hR*2
 idx = sqrt(q7*q7-th*th)*w/q7
 ah = ss*pin(0,adj3,100000*idx/ss)/100000
 y3 = hR+th
 dy = sqrt(w*w-ah*ah)*hR/w
 y5 = hR+dy
 y7 = y3+dy
 dh = (aw-th)/2
 y6 = b-aw/2
 sw = at2(ah,dy)
 iy = (hR+y3)/2
 dang = at2(idx,th/2)
 path edgeless: M l y6 L ah y5-dh L ah y5 A w hR sw dang-sw A w hR -dang sw+dang L ah y7+dh Z
 path edgeless darker: M r y3 A w hR 0 -cd4 L l t A w hR tcd4 cd4 Z
 path none: M r y3 A w hR 0 -cd4 L l t A w hR tcd4 cd4 L r y3 A w hR 0 sw L ah y7+dh L l y6 L ah y5-dh L ah y5 A w hR sw dang-sw
 sites: l th/2 ah y5-dh l y6 ah y7+dh r b-y3
curvedDownArrow adj1=25000 adj2=50000 adj3=25000
 like curvedRightArrow turn
 sites: l b-y3 r th/2 x1 y5-dh r y6 x1 y7+dh
curvedUpArrow adj1=25000 adj2=50000 adj3=25000
 like curvedLeftArrow turn
 sites: l y6 ah y5-dh l th/2 r b-y3 ah y7+dh
stripedRightArrow adj1=50000 adj2=50000
 x4 = ss*5/32
 dx5 = ss*pin(0,adj2,84375*w/ss)/100000
 x5 = r-dx5
 dy1 = h*pin(0,adj1,100000)/200000
 y1 = vc-dy1
 y2 = vc+dy1
 path: M l y1 L ssd32 y1 L ssd32 y2 L l y2 Z M ssd16 y1 L ssd8 y1 L ssd8 y2 L ssd16 y2 Z M x4 y1 L x5 y1 L x5 t L r vc L x5 b L x5 y2 L x4 y2 Z
 text: x4 y1 r-dy1*dx5/hd2 y2
 sites: x5 t l vc x5 b r vc
notchedRightArrow adj1=50000 adj2=50000
 dx2 = ss*pin(0,adj2,100000*w/ss)/100000
 x2 = r-dx2
 dy1 = h*pin(0,adj1,100000)/200000
 y1 = vc-dy1
 y2 = vc+dy1
 x1 = dy1*dx2/hd2
 path: M l y1 L x2 y1 L x2 t L r vc L x2 b L x2 y2 L l y2 L x1 vc Z
 text: x1 y1 r-x1 y2
 sites: x2 t x1 vc x2 b r vc
homePlate adj=50000
 x1 = r-ss*pin(0,adj,100000*w/ss)/100000
 path: M l t L x1 t L r vc L x1 b L l b Z
 text: l t (x1+r)/2 b
 sites: x1/2 t l vc x1/2 b r vc
chevron adj=50000
 x1 = ss*pin(0,adj,100000*w/ss)/100000
 x2 = r-x1
 d = x2-x1
 path: M l t L x2 t L r vc L x2 b L l b L x1 vc Z
 text: if(d,x1,l) t if(d,x2,r) b
 sites: x2/2 t x1 vc x2/2 b r vc
rightArrowCallout adj1=25000 adj2=25000 adj3=25000 adj4=64977
 a2 = pin(0,adj2,50000*h/ss)
 a1 = pin(0,adj1,a2*2)
 a3 = pin(0,adj3,100000*w/ss)
 d1 = ss*a2/100000
 d2 = ss*a1/200000
 x3 = r-ss*a3/100000
 x2 = w*pin(0,adj4,100000-a3*ss/w)/100000
 path: M l t L x2 t L x2 vc-d2 L x3 vc-d2 L x3 vc-d1 L r vc L x3 vc+d1 L x3 vc+d2 L x2 vc+d2 L x2 b L l b Z
 text: l t x2 b
 sites: x2/2 t l vc x2/2 b r vc
leftArrowCallout adj1=25000 adj2=25000 adj3=25000 adj4=64977
 like rightArrowCallout x
 sites: x2/2 t r vc x2/2 b l vc
downArrowCallout adj1=25000 adj2=25000 adj3=25000 adj4=64977
 like rightArrowCallout turn
 sites: l vc x2/2 t r vc x2/2 b
upArrowCallout adj1=25000 adj2=25000 adj3=25000 adj4=64977
 like downArrowCallout y
 sites: r vc x2 t l vc x2 b
leftRightArrowCallout adj1=25000 adj2=25000 adj3=25000 adj4=48123
 a2 = pin(0,adj2,50000*h/ss)
 a1 = pin(0,adj1,a2*2)
 a3 = pin(0,adj3,50000*w/ss)
 d1 = ss*a2/100000
 d2 = ss*a1/200000
 x1 = ss*a3/100000
 x4 = r-x1
 dx2 = w*pin(0,adj4,100000-a3*ss/wd2)/200000
 x2 = hc-dx2
 x3 = hc+dx2
 path: M l vc L x1 vc-d1 L x1 vc-d2 L x2 vc-d2 L x2 t L x3 t L x3 vc-d2 L x4 vc-d2 L x4 vc-d1 L r vc L x4 vc+d1 L x4 vc+d2 L x3 vc+d2 L x3 b L x2 b L x2 vc+d2 L x1 vc+d2 L x1 vc+d1 Z
 text: x2 t x3 b
upDownArrowCallout adj1=25000 adj2=25000 adj3=25000 adj4=48123
 like leftRightArrowCallout turn
 sites: l vc hc t r vc hc b
quadArrowCallout adj1=18515 adj2=18515 adj3=18515 adj4=48123
 a2 = pin(0,adj2,50000)
 a1 = pin(0,adj1,a2*2)
 a3 = pin(0,adj3,50000-a2)
 a4 = pin(a1,adj4,100000-a3*2)
 d2 = ss*a2/100000
 d3 = ss*a1/200000
 ah = ss*a3/100000
 dx = w*a4/200000
 dy = h*a4/200000
 x8 = r-ah
 y8 = b-ah
 path: M l vc L ah vc-d2 L ah vc-d3 L hc-dx vc-d3 L hc-dx vc-dy L hc-d3 vc-dy L hc-d3 ah L hc-d2 ah L hc t L hc+d2 ah L hc+d3 ah L hc+d3 vc-dy L hc+dx vc-dy L hc+dx vc-d3 L x8 vc-d3 L x8 vc-d2 L r vc L x8 vc+d2 L x8 vc+d3 L hc+dx vc+d3 L hc+dx vc+dy L hc+d3 vc+dy L hc+d3 y8 L hc+d2 y8 L hc b L hc-d2 y8 L hc-d3 y8 L hc-d3 vc+dy L hc-dx vc+dy L hc-dx vc+d3 L ah vc+d3 L ah vc+d2 Z
 text: hc-dx vc-dy hc+dx vc+dy
flowChartProcess
 like rect
flowChartAlternateProcess
 il = ssd6*29289/100000
 path: M l ssd6 A ssd6 ssd6 cd2 cd4 L r-ssd6 t A ssd6 ssd6 tcd4 cd4 L r b-ssd6 A ssd6 ssd6 0 cd4 L ssd6 b A ssd6 ssd6 cd4 cd4 Z
 text: il il r-il b-il
flowChartDecision
 like diamond
flowChartInputOutput
 path 5x5: M 0 5 L 1 0 L 5 0 L 4 5 Z
 text: w/5 t w*4/5 b
 sites: (r+w/5)/2 t hc t (l+w/5)/2 vc (l+w*4/5)/2 b hc b (r+w*4/5)/2 vc
flowChartPredefinedProcess
 path edgeless: M l t L r t L r b L l b Z
 path none 8x8: M 1 0 L 1 8 M 7 0 L 7 8
 path none: M l t L r t L r b L l b Z
 text: wd8 t w*7/8 b
flowChartInternalStorage
 path edgeless: M l t L r t L r b L l b Z
 path none 8x8: M 1 0 L 1 8 M 0 1 L 8 1
 path none: M l t L r t L r b L l b Z
 text: wd8 hd8 r b
flowChartDocument
 path 21600x21600: M 0 0 L 21600 0 L 21600 17322 C 10800 17322 10800 23922 0 20172 Z
 text: l t r h*17322/21600
 sites: hc t l vc hc h*0.93389 r vc
flowChartMultidocument
 path edgeless 21600x21600: M 0 20782 C 9298 23542 9298 18022 18595 18022 L 18595 3675 L 0 3675 Z M 1532 3675 L 1532 1815 L 20000 1815 L 20000 16252 C 19298 16252 18595 16352 18595 16352 L 18595 3675 Z M 2972 1815 L 2972 0 L 21600 0 L 21600 14392 C 20800 14392 20000 14467 20000 14467 L 20000 1815 Z
 path none 21600x21600: M 0 3675 L 18595 3675 L 18595 18022 C 9298 18022 9298 23542 0 20782 Z M 1532 3675 L 1532 1815 L 20000 1815 L 20000 16252 C 19298 16252 18595 16352 18595 16352 M 2972 1815 L 2972 0 L 21600 0 L 21600 14392 C 20800 14392 20000 14467 20000 14467
 text: l h*3675/21600 w*18595/21600 h*18022/21600
 sites: w*0.56880 t l vc (l+w*18595/21600)/2 h*0.96213 r vc
flowChartTerminator
 path 21600x21600: M 3475 0 L 18125 0 A 3475 10800 tcd4 cd2 L 3475 21600 A 3475 10800 cd4 cd2 Z
 text: w*1018/21600 h*3163/21600 w*20582/21600 h*18437/21600
flowChartPreparation
 path 10x10: M 0 5 L 2 0 L 8 0 L 10 5 L 8 10 L 2 10 Z
 text: w/5 t w*4/5 b
flowChartManualInput
 path 5x5: M 0 1 L 5 0 L 5 5 L 0 5 Z
 text: l h/5 r b
 sites: hc (t+h/5)/2 l vc hc b r vc
flowChartManualOperation
 path 5x5: M 0 0 L 5 0 L 4 5 L 1 5 Z
 text: w/5 t w*4/5 b
 sites: hc t (l+w/5)/2 vc hc b (r+w*4/5)/2 vc
flowChartConnector
 like ellipse
 sites: hc t hc-ix vc-iy l vc hc-ix vc+iy hc b hc+ix vc+iy r vc hc+ix vc-iy
flowChartOffpageConnector
 path 10x10: M 0 0 L 10 0 L 10 8 L 5 10 L 0 8 Z
 text: l t r h*4/5
flowChartPunchedCard
 path 5x5: M 0 1 L 1 0 L 5 0 L 5 5 L 0 5 Z
 text: l h/5 r b
flowChartPunchedTape
 path 20x20: M 0 2 A 5 2 cd2 -cd2 A 5 2 cd2 cd2 L 20 18 A 5 2 0 -cd2 A 5 2 0 cd2 Z
 text: l h/5 r h*4/5
 sites: hc (t+h/5)/2 l vc hc (b+h*4/5)/2 r vc
flowChartSummingJunction
 ix = cos(wd2,cd8)
 iy = sin(hd2,cd8)
 path edgeless: M l vc A wd2 hd2 cd2 cd2 A wd2 hd2 0 cd2 Z
 path none: M hc-ix vc-iy L hc+ix vc+iy M hc+ix vc-iy L hc-ix vc+iy
 path none: M l vc A wd2 hd2 cd2 cd2 A wd2 hd2 0 cd2 Z
 text: hc-ix vc-iy hc+ix vc+iy
 sites: hc t hc-ix vc-iy l vc hc-ix vc+iy hc b hc+ix vc+iy r vc hc+ix vc-iy
flowChartOr
 ix = cos(wd2,cd8)
 iy = sin(hd2,cd8)
 path edgeless: M l vc A wd2 hd2 cd2 cd2 A wd2 hd2 0 cd2 Z
 path none: M hc t L hc b M l vc L r vc
 path none: M l vc A wd2 hd2 cd2 cd2 A wd2 hd2 0 cd2 Z
 text: hc-ix vc-iy hc+ix vc+iy
 sites: hc t hc-ix vc-iy l vc hc-ix vc+iy hc b hc+ix vc+iy r vc hc+ix vc-iy
flowChartCollate
 path 2x2: M 0 0 L 2 0 L 1 1 L 2 2 L 0 2 L 1 1 Z
 text: wd4 hd4 w*3/4 h*3/4
 sites: hc t hc vc hc b
flowChartSort
 path edgeless 2x2: M 0 1 L 1 0 L 2 1 L 1 2 Z
 path none 2x2: M 0 1 L 2 1
 path none 2x2: M 0 1 L 1 0 L 2 1 L 1 2 Z
 text: wd4 hd4 w*3/4 h*3/4
flowChartExtract
 path 2x2: M 0 2 L 1 0 L 2 2 Z
 text: wd4 vc w*3/4 b
 sites: hc t wd4 vc hc b w*3/4 vc
flowChartMerge
 path 2x2: M 0 0 L 2 0 L 1 2 Z
 text: wd4 t w*3/4 vc
 sites: hc t wd4 vc hc b w*3/4 vc
flowChartOfflineStorage
 path edgeless 10x10: M 0 0 L 10 0 L 5 10 Z
 path none 5x5: M 2 4 L 3 4
 path none 10x10: M 0 0 L 10 0 L 5 10 Z
 text: wd4 t w*3/4 vc
 sites: w*3/4 vc hc b wd4 vc hc t
flowChartOnlineStorage
 path 6x6: M 1 0 L 6 0 A 1 3 tcd4 -cd2 L 1 6 A 1 3 cd4 cd2 Z
 text: wd6 t w*5/6 b
 sites: hc t l vc hc b w*5/6 vc
flowChartDelay
 path: M l t L hc t A wd2 hd2 tcd4 cd2 L l b Z
 text: l vc-sin(hd2,cd8) hc+cos(wd2,cd8) vc+sin(hd2,cd8)
flowChartMagneticTape
 ix = cos(wd2,cd8)
 iy = sin(hd2,cd8)
 path: M hc b A wd2 hd2 cd4 cd4 A wd2 hd2 cd2 cd4 A wd2 hd2 tcd4 cd4 A wd2 hd2 0 at2(w,h) L r vc+iy L r b Z
 text: hc-ix vc-iy hc+ix vc+iy
flowChartMagneticDisk
 path edgeless 6x6: M 0 1 A 3 1 cd2 cd2 L 6 5 A 3 1 0 cd2 Z
 path none 6x6: M 6 1 A 3 1 0 cd2
 path none 6x6: M 0 1 A 3 1 cd2 cd2 L 6 5 A 3 1 0 cd2 Z
 text: l h/3 r h*5/6
 sites: hc h/3 hc t l vc hc b r vc
flowChartMagneticDrum
 path edgeless 6x6: M 1 0 L 5 0 A 1 3 tcd4 cd2 L 1 6 A 1 3 cd4 cd2 Z
 path none 6x6: M 5 6 A 1 3 cd4 cd2
 path none 6x6: M 1 0 L 5 0 A 1 3 tcd4 cd2 L 1 6 A 1 3 cd4 cd2 Z
 text: wd6 t w*2/3 b
 sites: hc t l vc hc b w*2/3 vc r vc
flowChartDisplay
 path 6x6: M 0 3 L 1 0 L 5 0 A 1 3 tcd4 cd2 L 1 6 Z
 text: wd6 t w*5/6 b
irregularSeal1
 path 21600x21600: M 10800 5800 L 14522 0 L 14155 5325 L 18380 4457 L 16702 7315 L 21097 8137 L 17607 10475 L 21600 13290 L 16837 12942 L 18145 18095 L 14020 14457 L 13247 19737 L 10532 14935 L 8485 21600 L 7715 15627 L 4762 17617 L 5667 13937 L 135 14587 L 3722 11775 L 0 8615 L 4627 7617 L 370 2295 L 7312 6320 L 8352 2295 Z
 text: w*4627/21600 h*6320/21600 w*16702/21600 h*13937/21600
 sites: w*0.67232 t l h*0.39884 w*0.39282 b r h*0.61528
irregularSeal2
 path 21600x21600: M 11462 4342 L 14790 0 L 14525 5777 L 18007 3172 L 16380 6532 L 21600 6645 L 16985 9402 L 18270 11290 L 16380 12310 L 18877 15632 L 14640 14350 L 14942 17370 L 12180 15935 L 11612 18842 L 9872 17370 L 8700 19712 L 7527 18125 L 4917 21600 L 4805 18240 L 1285 17825 L 3330 15370 L 0 12877 L 3935 11592 L 1172 8270 L 5372 7817 L 4502 3625 L 8550 6382 L 9722 1887 Z
 text: w*5372/21600 h*6382/21600 w*14640/21600 h*15935/21600
 sites: w*0.45009 h*0.08736 l h*0.59616 w*0.53759 h*0.87231 r h*0.30764
star4 adj=12500
 star: 4 adj 100000 100000
 sites: @0 @3 @2 @1
star5 adj=19098 hf=105146 vf=110557
 star: 5 adj hf vf
 sites: @0 @4 @3 @2 @1
star6 adj=28868 hf=115470
 star: 6 adj hf 100000
 sites: @1 @2 @3 @4 @5 @0
star7 adj=34601 hf=102572 vf=105210
 star: 7 adj hf vf
 sites: @1 @2 @3 @4 @5 @6 @0
star8 adj=37500
 star: 8 adj 100000 100000
 sites: @2 @3 @4 @5 @6 @7 @0 @1
star10 adj=42533 hf=105146
 star: 10 adj hf 100000
 sites: @2 @3 @4 @5 @6 @7 @8 @9 @0 @1
star12 adj=37500
 star: 12 adj 100000 100000
 sites: @2 @3 @4 @5 @6 @7 @8 @9 @10 @11 @0 @1
star16 adj=37500
 star: 16 adj 100000 100000
 sites: @2 @3 @4 @5 @6 @7 @8 @9 @10 @11 @12 @13 @14 @15 @0 @1
star24 adj=37500
 star: 24 adj 100000 100000
 sites: @0 @18 @12 @6
star32 adj=37500
 star: 32 adj 100000 100000
 sites: @0 @24 @16 @8
ribbon adj1=16667 adj2=50000
 a1 = pin(0,adj1,33333)
 dx2 = w*pin(25000,adj2,75000)/200000
 x10 = r-wd8
 x2 = hc-dx2
 x9 = hc+dx2
 x3 = x2+wd32
 x8 = x9-wd32
 x5 = x2+wd8
 x6 = x9-wd8
 x4 = x5-wd32
 x7 = x6+wd32
 y1 = h*a1/200000
 y2 = h*a1/100000
 y4 = b-y2
 y3 = y4/2
 hR = h*a1/400000
 y5 = b-hR
 path edgeless: M l t L x4 t A wd32 hR tcd4 cd2 L x3 y1 A wd32 hR tcd4 -cd2 L x8 y2 A wd32 hR cd4 -cd2 L x7 y1 A wd32 hR cd4 cd2 L r t L x10 y3 L r y4 L x9 y4 L x9 y5 A wd32 hR 0 cd4 L x3 b A wd32 hR cd4 cd4 L x2 y4 L l y4 L wd8 y3 Z
 path edgeless darker: M x5 hR A wd32 hR 0 cd4 L x3 y1 A wd32 hR tcd4 -cd2 L x5 y2 Z M x6 hR A wd32 hR cd2 -cd4 L x8 y1 A wd32 hR tcd4 cd2 L x6 y2 Z
 path none: M l t L x4 t A wd32 hR tcd4 cd2 L x3 y1 A wd32 hR tcd4 -cd2 L x8 y2 A wd32 hR cd4 -cd2 L x7 y1 A wd32 hR cd4 cd2 L r t L x10 y3 L r y4 L x9 y4 L x9 y5 A wd32 hR 0 cd4 L x3 b A wd32 hR cd4 cd4 L x2 y4 L l y4 L wd8 y3 Z M x5 hR L x5 y2 M x6 y2 L x6 hR M x2 y4 L x2 y2-hR M x9 y2-hR L x9 y4
 text: x2 y2 x9 b
 sites: hc y2 wd8 y3 hc b x10 y3
ribbon2 adj1=16667 adj2=50000
 like ribbon y
 sites: hc b wd8 y3 hc y2 x10 y3
ellipseRibbon adj1=25000 adj2=50000 adj3=12500
 a1 = pin(0,adj1,100000)
 a3 = pin(max(0,a1-(100000-a1)/2),adj3,a1)
 dx2 = w*pin(25000,adj2,75000)/200000
 x2 = hc-dx2
 x3 = x2+wd8
 x4 = r-x3
 x5 = r-x2
 x6 = r-wd8
 dy1 = h*a3/100000
 f1 = 4*dy1/w
 y1 = f1*(x3-x3*x3/w)
 cx1 = x3/2
 cy1 = f1*cx1
 rh = b-h*a1/100000
 q1 = b-rh
 dy3 = q1-dy1
 q5 = f1*(x2-x2*x2/w)
 y3 = q5+dy3
 cy3 = dy1+dy3-y3+dy1+dy3
 y2 = (dy1*14/16+rh)/2
 y5 = q5+rh
 y6 = y3+rh
 cx4 = x2/2
 cy4 = f1*cx4+rh
 cy6 = cy3+rh
 y7 = y1+dy3
 cy7 = q1+q1-y7
 path edgeless: M l t Q cx1 cy1 x3 y1 L x2 y3 Q hc cy3 x5 y3 L x4 y1 Q r-cx1 cy1 r t L x6 y2 L r rh Q r-cx4 cy4 x5 y5 L x5 y6 Q hc cy6 x2 y6 L x2 y5 Q cx4 cy4 l rh L wd8 y2 Z
 path edgeless darker: M x3 y7 L x3 y1 L x2 y3 Q hc cy3 x5 y3 L x4 y1 L x4 y7 Q hc cy7 x3 y7 Z
 path none: M l t Q cx1 cy1 x3 y1 L x2 y3 Q hc cy3 x5 y3 L x4 y1 Q r-cx1 cy1 r t L x6 y2 L r rh Q r-cx4 cy4 x5 y5 L x5 y6 Q hc cy6 x2 y6 L x2 y5 Q cx4 cy4 l rh L wd8 y2 Z M x2 y5 L x2 y3 M x5 y3 L x5 y5 M x3 y1 L x3 y7 M x4 y7 L x4 y1
 text: x2 q1 x5 y6
 sites: hc q1 wd8 y2 hc b x6 y2
ellipseRibbon2 adj1=25000 adj2=50000 adj3=12500
 like ellipseRibbon y
 sites: hc b wd8 y2 hc q1 x6 y2
verticalScroll adj=12500
 ch = ss*pin(0,adj,25000)/100000
 ch2 = ch/2
 ch4 = ch/4
 x3 = ch+ch2
 x4 = ch+ch
 x6 = r-ch
 x7 = r-ch2
 y3 = b-ch
 y4 = b-ch2
 path edgeless: M ch2 b A ch2 ch2 cd4 -cd4 L ch2 y4 A ch4 ch4 cd4 -cd2 L ch y3 L ch ch2 A ch2 ch2 cd2 cd4 L x7 t A ch2 ch2 tcd4 cd2 L x6 ch L x6 y4 A ch2 ch2 0 cd4 Z M x4 ch2 A ch2 ch2 0 cd4 A ch4 ch4 cd4 cd2 Z
 path edgeless darker: M x4 ch2 A ch2 ch2 0 cd4 A ch4 ch4 cd4 cd2 Z M ch y4 A ch2 ch2 0 tcd4 A ch4 ch4 tcd4 cd2 Z
 path none: M ch y3 L ch ch2 A ch2 ch2 cd2 cd4 L x7 t A ch2 ch2 tcd4 cd2 L x6 ch L x6 y4 A ch2 ch2 0 cd4 L ch2 b A ch2 ch2 cd4 cd2 Z M x3 t A ch2 ch2 tcd4 cd2 A ch4 ch4 cd4 cd2 L x4 ch2 M x6 ch L x3 ch M ch2 y3 A ch4 ch4 tcd4 cd2 L ch y4 M ch2 b A ch2 ch2 cd4 -cd4 L ch y3
 text: ch ch x6 y4
 sites: hc t ch vc hc b x6 vc
horizontalScroll adj=12500
 like verticalScroll turn
 sites: ch vc hc t x6 vc hc b
wave adj1=12500 adj2=0
 y1 = h*pin(0,adj1,20000)/100000
 a2 = pin(-10000,adj2,10000)
 dy2 = y1*10/3
 y4 = b-y1
 of2 = w*a2/50000
 x2 = l-if(of2,0,of2)
 dx5 = if(of2,of2,0)
 x5 = r-dx5
 dx3 = (x5-x2)/3
 x3 = x2+dx3
 x4 = (x3+x5)/2
 x6 = dx5
 x10 = r+if(of2,0,of2)
 x7 = x6+dx3
 x8 = (x7+x10)/2
 path: M x2 y1 C x3 y1-dy2 x4 y1+dy2 x5 y1 L x10 y4 C x8 y4+dy2 x7 y4-dy2 x6 y4 Z
 text: max(x2,x6) y1*2 min(x5,x10) b-y1*2
 sites: hc y1 l vc hc y4 r vc
doubleWave adj1=6250 adj2=0
 y1 = h*pin(0,adj1,12500)/100000
 a2 = pin(-10000,adj2,10000)
 dy2 = y1*10/3
 y4 = b-y1
 of2 = w*a2/50000
 x2 = l-if(of2,0,of2)
 dx8 = if(of2,of2,0)
 x8 = r-dx8
 dx3 = (x8-x2)/6
 dx4 = (x8-x2)/3
 x5 = (x2+x8)/2
 x9 = dx8
 x15 = r+if(of2,0,of2)
 x12 = (x9+x15)/2
 path: M x2 y1 C x2+dx3 y1-dy2 x2+dx4 y1+dy2 x5 y1 C x5+dx3 y1-dy2 (x5+dx3+x8)/2 y1+dy2 x8 y1 L x15 y4 C (x12+dx3+x15)/2 y4+dy2 x12+dx3 y4-dy2 x12 y4 C x9+dx4 y4+dy2 x9+dx3 y4-dy2 x9 y4 Z
 text: max(x2,x9) y1*2 min(x8,x15) b-y1*2
 sites: hc y1 l vc hc y4 r vc
wedgeRectCallout adj1=-20833 adj2=62500
 dx = w*adj1/100000
 dy = h*adj2/100000
 xp = hc+dx
 yp = vc+dy
 dz = abs(dy)-abs(dx*h/w)
 x1 = w*if(dx,7,2)/12
 x2 = w*if(dx,10,5)/12
 y1 = h*if(dy,7,2)/12
 y2 = h*if(dy,10,5)/12
 path: M l t L x1 t L if(dz,if(dy,x1,xp),x1) if(dz,if(dy,t,min(yp,t)),t) L x2 t L r t L r y1 L if(dz,r,if(dx,max(xp,r),r)) if(dz,y1,if(dx,yp,y1)) L r y2 L r b L x2 b L if(dz,if(dy,xp,x1),x1) if(dz,if(dy,max(yp,b),b),b) L x1 b L l b L l y2 L if(dz,l,if(dx,l,min(xp,l))) if(dz,y1,if(dx,y1,yp)) L l y1 Z
 sites: hc t l vc hc b r vc if(dz,if(dy,xp,x1),x1) vc+dy
wedgeRoundRectCallout adj1=-20833 adj2=62500 adj3=16667
 dx = w*adj1/100000
 dy = h*adj2/100000
 xp = hc+dx
 yp = vc+dy
 dz = abs(dy)-abs(dx*h/w)
 x1 = w*if(dx,7,2)/12
 x2 = w*if(dx,10,5)/12
 y1 = h*if(dy,7,2)/12
 y2 = h*if(dy,10,5)/12
 u1 = ss*adj3/100000
 il = u1*29289/100000
 path: M l u1 A u1 u1 cd2 cd4 L x1 t L if(dz,if(dy,x1,xp),x1) if(dz,if(dy,t,min(yp,t)),t) L x2 t L r-u1 t A u1 u1 tcd4 cd4 L r y1 L if(dz,r,if(dx,max(xp,r),r)) if(dz,y1,if(dx,yp,y1)) L r y2 L r b-u1 A u1 u1 0 cd4 L x2 b L if(dz,if(dy,xp,x1),x1) if(dz,if(dy,max(yp,b),b),b) L x1 b L u1 b A u1 u1 cd4 cd4 L l y2 L if(dz,l,if(dx,l,min(xp,l))) if(dz,y1,if(dx,y1,yp)) L l y1 Z
 text: il il r-il b-il
 sites: hc t l vc hc b r vc if(dz,if(dy,xp,x1),x1) vc+dy
wedgeEllipseCallout adj1=-20833 adj2=62500
 dx = w*adj1/100000
 dy = h*adj2/100000
 pang = at2(dx*h,dy*w)
 q = mod(dx/wd2,dy/hd2,0)
 f = if(q-1,1,1/q)
 dx1 = cos(wd2,pang+660000)
 dy1 = sin(hd2,pang+660000)
 dx2 = cos(wd2,pang-660000)
 dy2 = sin(hd2,pang-660000)
 s = at2(dx1,dy1)
 d = at2(dx2,dy2)-s
 ix = cos(wd2,cd8)
 iy = sin(hd2,cd8)
 path: M hc+dx*f vc+dy*f L hc+dx1 vc+dy1 A wd2 hd2 s if(d,d,d+cd) Z
 text: hc-ix vc-iy hc+ix vc+iy
 sites: hc t hc-ix vc-iy l vc hc-ix vc+iy hc b hc+ix vc+iy r vc hc+ix vc-iy hc+dx*f vc+dy*f
cloud
 path 43200x43200: M 3900 14370 A 6753 9190 -11429249 7426832 A 5333 7267 -8646143 5396714 A 4365 5945 -8748475 5983381 A 4857 6595 -7859164 7034504 A 5333 7273 -4722533 6541615 A 6775 9220 -2776035 7816140 A 5785 7867 37501 6842000 A 6752 9215 1347096 6910353 A 7720 10543 3974558 4542661 A 4360 5918 -16496525 8804134 A 4345 5945 -14809710 9151131 Z
 path none 43200x43200: M 4693 26177 A 4345 5945 5204520 1585770 M 6928 34899 A 4360 5918 4416628 686848 M 16478 39090 A 6752 9215 8257449 844866 M 28827 34751 A 6752 9215 387196 959901 M 34129 22954 A 5785 7867 -4217541 4255042 M 41798 15354 A 5333 7273 1819082 1665090 M 38324 5426 A 4857 6595 -824660 891534 M 29078 3952 A 4857 6595 -8950887 1091722 M 22141 4720 A 4365 5945 -9809656 1061181 M 14000 5192 A 6753 9190 -4002417 739161 M 4127 15789 A 6753 9190 9459261 711490
 text: w*2977/21600 h*3262/21600 w*17087/21600 h*17337/21600
 sites: w*0.99917 vc hc h*0.99893 w*0.00310 vc hc h*0.05718
cloudCallout adj1=-20833 adj2=62500
 dx = w*adj1/100000
 dy = h*adj2/100000
 xp = hc+dx
 yp = vc+dy
 ht = cat2(hd2,dx,dy)
 wt = sat2(wd2,dx,dy)
 g6 = hc+cat2(wd2,ht,wt)-xp
 g7 = vc+sat2(hd2,ht,wt)-yp
 g8 = mod(g6,g7,0)
 g11 = (g8-ss*6600/21600)/3
 g12 = ss*1800/21600
 g13 = g11+g12
 g20 = ss*4800/21600+g11*2
 g25 = ss*1200/21600
 g26 = ss*600/21600
 path 43200x43200: M 3900 14370 A 6753 9190 -11429249 7426832 A 5333 7267 -8646143 5396714 A 4365 5945 -8748475 5983381 A 4857 6595 -7859164 7034504 A 5333 7273 -4722533 6541615 A 6775 9220 -2776035 7816140 A 5785 7867 37501 6842000 A 6752 9215 1347096 6910353 A 7720 10543 3974558 4542661 A 4360 5918 -16496525 8804134 A 4345 5945 -14809710 9151131 Z
 path: M xp+g26 yp A g26 g26 0 cd2 A g26 g26 cd2 cd2 Z M xp+g13*g6/g8+g25 yp+g13*g7/g8 A g25 g25 0 cd2 A g25 g25 cd2 cd2 Z M xp+g20*g6/g8+g12 yp+g20*g7/g8 A g12 g12 0 cd2 A g12 g12 cd2 cd2 Z
 path none 43200x43200: M 4693 26177 A 4345 5945 5204520 1585770 M 6928 34899 A 4360 5918 4416628 686848 M 16478 39090 A 6752 9215 8257449 844866 M 28827 34751 A 6752 9215 387196 959901 M 34129 22954 A 5785 7867 -4217541 4255042 M 41798 15354 A 5333 7273 1819082 1665090 M 38324 5426 A 4857 6595 -824660 891534 M 29078 3952 A 4857 6595 -8950887 1091722 M 22141 4720 A 4365 5945 -9809656 1061181 M 14000 5192 A 6753 9190 -4002417 739161 M 4127 15789 A 6753 9190 9459261 711490
 text: w*2977/21600 h*3262/21600 w*17087/21600 h*17337/21600
 sites: w*0.00310 vc hc h*0.99893 w*0.99917 vc hc h*0.05718 hc+dx yp
borderCallout1 adj1=18750 adj2=-8333 adj3=112500 adj4=-38333
 path: M l t L r t L r b L l b Z
 path none: M w*adj2/100000 h*adj1/100000 L w*adj4/100000 h*adj3/100000
 sites: r vc hc b l vc hc t
borderCallout2 adj1=18750 adj2=-8333 adj3=18750 adj4=-16667 adj5=112500 adj6=-46667
 path: M l t L r t L r b L l b Z
 path none: M w*adj2/100000 h*adj1/100000 L w*adj4/100000 h*adj3/100000 L w*adj6/100000 h*adj5/100000
 sites: r vc hc b l vc hc t
borderCallout3 adj1=18750 adj2=-8333 adj3=18750 adj4=-16667 adj5=100000 adj6=-16667 adj7=112963 adj8=-8333
 path: M l t L r t L r b L l b Z
 path none: M w*adj2/100000 h*adj1/100000 L w*adj4/100000 h*adj3/100000 L w*adj6/100000 h*adj5/100000 L w*adj8/100000 h*adj7/100000
 sites: r vc hc b l vc hc t
accentCallout1 adj1=18750 adj2=-8333 adj3=112500 adj4=-38333
 path edgeless: M l t L r t L r b L l b Z
 path none: M w*adj2/100000 t L w*adj2/100000 b
 path none: M w*adj2/100000 h*adj1/100000 L w*adj4/100000 h*adj3/100000
 sites: r vc hc b l vc hc t
accentCallout2 adj1=18750 adj2=-8333 adj3=18750 adj4=-16667 adj5=112500 adj6=-46667
 path edgeless: M l t L r t L r b L l b Z
 path none: M w*adj2/100000 t L w*adj2/100000 b
 path none: M w*adj2/100000 h*adj1/100000 L w*adj4/100000 h*adj3/100000 L w*adj6/100000 h*adj5/100000
 sites: r vc hc b l vc hc t
accentCallout3 adj1=18750 adj2=-8333 adj3=18750 adj4=-16667 adj5=100000 adj6=-16667 adj7=112963 adj8=-8333
 path edgeless: M l t L r t L r b L l b Z
 path none: M w*adj2/100000 t L w*adj2/100000 b
 path none: M w*adj2/100000 h*adj1/100000 L w*adj4/100000 h*adj3/100000 L w*adj6/100000 h*adj5/100000 L w*adj8/100000 h*adj7/100000
 sites: r vc hc b l vc hc t
callout1 adj1=18750 adj2=-8333 adj3=112500 adj4=-38333
 path edgeless: M l t L r t L r b L l b Z
 path none: M w*adj2/100000 h*adj1/100000 L w*adj4/100000 h*adj3/100000
 sites: r vc hc b l vc hc t
callout2 adj1=18750 adj2=-8333 adj3=18750 adj4=-16667 adj5=112500 adj6=-46667
 path edgeless: M l t L r t L r b L l b Z
 path none: M w*adj2/100000 h*adj1/100000 L w*adj4/100000 h*adj3/100000 L w*adj6/100000 h*adj5/100000
 sites: r vc hc b l vc hc t
callout3 adj1=18750 adj2=-8333 adj3=18750 adj4=-16667 adj5=100000 adj6=-16667 adj7=112963 adj8=-8333
 path edgeless: M l t L r t L r b L l b Z
 path none: M w*adj2/100000 h*adj1/100000 L w*adj4/100000 h*adj3/100000 L w*adj6/100000 h*adj5/100000 L w*adj8/100000 h*adj7/100000
 sites: r vc hc b l vc hc t
accentBorderCallout1 adj1=18750 adj2=-8333 adj3=112500 adj4=-38333
 path: M l t L r t L r b L l b Z
 path none: M w*adj2/100000 t L w*adj2/100000 b
 path none: M w*adj2/100000 h*adj1/100000 L w*adj4/100000 h*adj3/100000
 sites: r vc hc b l vc hc t
accentBorderCallout2 adj1=18750 adj2=-8333 adj3=18750 adj4=-16667 adj5=112500 adj6=-46667
 path: M l t L r t L r b L l b Z
 path none: M w*adj2/100000 t L w*adj2/100000 b
 path none: M w*adj2/100000 h*adj1/100000 L w*adj4/100000 h*adj3/100000 L w*adj6/100000 h*adj5/100000
 sites: r vc hc b l vc hc t
accentBorderCallout3 adj1=18750 adj2=-8333 adj3=18750 adj4=-16667 adj5=100000 adj6=-16667 adj7=112963 adj8=-8333
 path: M l t L r t L r b L l b Z
 path none: M w*adj2/100000 t L w*adj2/100000 b
 path none: M w*adj2/100000 h*adj1/100000 L w*adj4/100000 h*adj3/100000 L w*adj6/100000 h*adj5/100000 L w*adj8/100000 h*adj7/100000
 sites: r vc hc b l vc hc t
round1Rect adj=16667
 d = ss*pin(0,adj,50000)/100000
 path: M l t L r-d t A d d tcd4 cd4 L r b L l b Z
 text: l t r-d*29289/100000 b
round2SameRect adj1=16667 adj2=0
 t1 = ss*pin(0,adj1,50000)/100000
 b1 = ss*pin(0,adj2,50000)/100000
 il = max(t1,b1)*29289/100000
 path: M t1 t L r-t1 t A t1 t1 tcd4 cd4 L r b-b1 A b1 b1 0 cd4 L b1 b A b1 b1 cd4 cd4 L l t1 A t1 t1 cd2 cd4 Z
 text: il t1*29289/100000 r-il b-b1*29289/100000
 sites: r vc hc b l vc hc t
round2DiagRect adj1=16667 adj2=0
 x1 = ss*pin(0,adj1,50000)/100000
 a = ss*pin(0,adj2,50000)/100000
 d = max(x1,a)*29289/100000
 path: M x1 t L r-a t A a a tcd4 cd4 L r b-x1 A x1 x1 0 cd4 L a b A a a cd4 cd4 L l x1 A x1 x1 cd2 cd4 Z
 text: d d r-d b-d
 sites: r vc hc b l vc hc t
snipRoundRect adj1=16667 adj2=16667
 x1 = ss*pin(0,adj1,50000)/100000
 d = ss*pin(0,adj2,50000)/100000
 il = x1*29289/100000
 path: M x1 t L r-d t L r d L r b L l b L l x1 A x1 x1 cd2 cd4 Z
 text: il il r-d/2 b
 sites: r vc hc b l vc hc t
snip1Rect adj=16667
 d = ss*pin(0,adj,50000)/100000
 path: M l t L r-d t L r d L r b L l b Z
 text: l d/2 r-d/2 b
 sites: r vc hc b l vc hc t
snip2SameRect adj1=16667 adj2=0
 t1 = ss*pin(0,adj1,50000)/100000
 b1 = ss*pin(0,adj2,50000)/100000
 il = max(t1,b1)/2
 path: M t1 t L r-t1 t L r t1 L r b-b1 L r-b1 b L b1 b L l b-b1 L l t1 Z
 text: il t1/2 r-il b-b1/2
 sites: r vc hc b l vc hc t
snip2DiagRect adj1=0 adj2=16667
 l1 = ss*pin(0,adj1,50000)/100000
 r1 = ss*pin(0,adj2,50000)/100000
 il = max(l1,r1)/2
 path: M l1 t L r-r1 t L r r1 L r b-l1 L r-l1 b L r1 b L l b-r1 L l l1 Z
 text: il il r-il b-il
 sites: r vc hc b l vc hc t
frame adj1=12500
 x1 = ss*pin(0,adj1,50000)/100000
 path: M l t L r t L r b L l b Z M x1 x1 L x1 b-x1 L r-x1 b-x1 L r-x1 x1 Z
 text: x1 x1 r-x1 b-x1
halfFrame adj1=33333 adj2=33333
 x1 = ss*pin(0,adj2,100000*w/ss)/100000
 y1 = ss*pin(0,adj1,100000*(h-h*x1/w)/ss)/100000
 path: M l t L r t L r-y1*w/h y1 L x1 y1 L x1 b-x1*h/w L l b Z
 sites: (r+r-y1*w/h)/2 x1/2 x1/2 (b+b-x1*h/w)/2 l vc hc t
corner adj1=50000 adj2=50000
 x1 = ss*pin(0,adj2,100000*w/ss)/100000
 y1 = b-ss*pin(0,adj1,100000*h/ss)/100000
 d = w-h
 path: M l t L x1 t L x1 y1 L r y1 L r b L l b Z
 text: l if(d,y1,t) if(d,r,x1) b
 sites: r b-x1/2 hc b l vc x1/2 t
diagStripe adj=50000
 a = pin(0,adj,100000)
 x2 = w*a/100000
 y2 = h*a/100000
 path: M l y2 L x2 t L r t L l b Z
 text: l t (x2+r)/2 (y2+b)/2
 sites: hc vc l (y2+b)/2 x2/2 y2/2 (x2+r)/2 t
leftRightRibbon adj1=50000 adj2=50000 adj3=16667
 a3 = pin(0,adj3,33333)
 a1 = pin(0,adj1,100000-a3)
 x1 = ss*pin(0,adj2,100000*(wd2-wd32)/ss)/100000
 x4 = r-x1
 dy1 = h*a1/200000
 dy2 = 0-h*a3/200000
 ly1 = vc+dy2-dy1
 ry4 = vc+dy1-dy2
 ly2 = ly1+dy1
 ry3 = b-ly2
 ly4 = ly2*2
 ry1 = b-ly4
 ly3 = ly4-ly1
 ry2 = b-ly3
 hR = a3*ss/400000
 x2 = hc-wd32
 x3 = hc+wd32
 y1 = ly1+hR
 path edgeless: M l ly2 L x1 t L x1 ly1 L hc ly1 A wd32 hR tcd4 cd2 A wd32 hR tcd4 -cd2 L x4 ry2 L x4 ry1 L r ry3 L x4 b L x4 ry4 L hc ry4 A wd32 hR cd4 cd4 L x2 ly3 L x1 ly3 L x1 ly4 Z
 path edgeless darker: M x3 y1 A wd32 hR 0 cd4 A wd32 hR tcd4 -cd2 L x3 ry2 Z
 path none: M l ly2 L x1 t L x1 ly1 L hc ly1 A wd32 hR tcd4 cd2 A wd32 hR tcd4 -cd2 L x4 ry2 L x4 ry1 L r ry3 L x4 b L x4 ry4 L hc ry4 A wd32 hR cd4 cd4 L x2 ly3 L x1 ly3 L x1 ly4 Z M x3 y1 L x3 ry2 M x2 ry2-hR L x2 ly3
 text: x1 ly1 x4 ry4
 sites: r ry3 x4 b x1 ly4 l ly2 x1 t x4 ry1
mathPlus adj1=23520
 dx1 = w*73490/200000
 dy1 = h*73490/200000
 d2 = ss*pin(0,adj1,73490)/200000
 path: M hc-dx1 vc-d2 L hc-d2 vc-d2 L hc-d2 vc-dy1 L hc+d2 vc-dy1 L hc+d2 vc-d2 L hc+dx1 vc-d2 L hc+dx1 vc+d2 L hc+d2 vc+d2 L hc+d2 vc+dy1 L hc-d2 vc+dy1 L hc-d2 vc+d2 L hc-dx1 vc+d2 Z
 text: hc-dx1 vc-d2 hc+dx1 vc+d2
 sites: hc+dx1 vc hc vc+dy1 hc-dx1 vc hc vc-dy1
mathMinus adj1=23520
 dx1 = w*73490/200000
 dy1 = h*pin(0,adj1,100000)/200000
 path: M hc-dx1 vc-dy1 L hc+dx1 vc-dy1 L hc+dx1 vc+dy1 L hc-dx1 vc+dy1 Z
 text: hc-dx1 vc-dy1 hc+dx1 vc+dy1
 sites: hc+dx1 vc hc vc+dy1 hc-dx1 vc hc vc-dy1
mathMultiply adj1=23520
 th = ss*pin(0,adj1,51965)/100000
 a = at2(w,h)
 lM = mod(w,h,0)*48035/100000
 xM = cos(lM,a)/2
 yM = sin(lM,a)/2
 dx = sin(th,a)/2
 dy = cos(th,a)/2
 xA = xM-dx
 yA = yM+dy
 xB = xM+dx
 yB = yM-dy
 yC = tan(hc-xB,a)+yB
 xD = r-xB
 xE = r-xA
 xFE = (vc-yA)/tan(1,a)
 path: M xA yA L xB yB L hc yC L xD yB L xE yA L xE-xFE vc L xE b-yA L xD b-yB L hc b-yC L xB b-yB L xA b-yA L xA+xFE vc Z
 text: xA yB xE b-yB
 sites: xM yM r-xM yM r-xM b-yM xM b-yM
mathDivide adj1=23520 adj2=5880 adj3=11760
 a1 = pin(1000,adj1,36745)
 a3 = pin(1000,adj3,min((73490-a1)/4,36745*w/h))
 a2 = pin(0,adj2,73490-4*a3-a1)
 dy1 = h*a1/200000
 rad = h*a3/100000
 dx1 = w*73490/200000
 y1 = vc-dy1-h*a2/100000-rad-rad
 path: M hc y1 A rad rad tcd4 cd2 A rad rad cd4 cd2 Z M hc b-y1 A rad rad cd4 cd2 A rad rad tcd4 cd2 Z M hc-dx1 vc-dy1 L hc+dx1 vc-dy1 L hc+dx1 vc+dy1 L hc-dx1 vc+dy1 Z
 text: hc-dx1 vc-dy1 hc+dx1 vc+dy1
 sites: hc+dx1 vc hc b-y1 hc-dx1 vc hc y1
mathEqual adj1=23520 adj2=11760
 a1 = pin(0,adj1,36745)
 dy1 = h*a1/100000
 dy2 = h*pin(0,adj2,100000-a1*2)/200000
 dx1 = w*73490/200000
 path: M hc-dx1 vc-dy2-dy1 L hc+dx1 vc-dy2-dy1 L hc+dx1 vc-dy2 L hc-dx1 vc-dy2 Z M hc-dx1 vc+dy2 L hc+dx1 vc+dy2 L hc+dx1 vc+dy2+dy1 L hc-dx1 vc+dy2+dy1 Z
 text: hc-dx1 vc-dy2-dy1 hc+dx1 vc+dy2+dy1
 sites: hc+dx1 (vc-dy2-dy1+vc-dy2)/2 hc+dx1 (vc+dy2+vc+dy2+dy1)/2 hc vc+dy2+dy1 hc-dx1 (vc-dy2-dy1+vc-dy2)/2 hc-dx1 (vc+dy2+vc+dy2+dy1)/2 hc vc-dy2-dy1
mathNotEqual adj1=23520 adj2=6600000 adj3=11760
 a1 = pin(0,adj1,50000)
 ang = pin(4200000,adj2,6600000)-cd4
 dy1 = h*a1/100000
 dy2 = h*pin(0,adj3,100000-a1*2)/200000
 dx1 = w*73490/200000
 x1 = hc-dx1
 x8 = hc+dx1
 y2 = vc-dy2
 y3 = vc+dy2
 y1 = y2-dy1
 y4 = y3+dy1
 xa = tan(hd2,ang)
 len = mod(xa,hd2,0)
 bhw = len*dy1/hd2
 x7 = hc+xa-bhw/2
 rx7 = x7+bhw
 dx7 = dy1*hd2/len
 rx = if(ang,x7+dx7,rx7)
 lx = if(ang,x7,rx7-dx7)
 dy3 = dy1*xa/len
 ry = if(ang,dy3,t)
 ly = if(ang,t,0-dy3)
 path: M x1 y1 L x7-xa*y1/hd2 y1 L lx ly L rx ry L rx7-xa*y1/hd2 y1 L x8 y1 L x8 y2 L rx7-xa*y2/hd2 y2 L rx7-xa*y3/hd2 y3 L x8 y3 L x8 y4 L rx7-xa*y4/hd2 y4 L w-lx h-ly L w-rx h-ry L x7-xa*y4/hd2 y4 L x1 y4 L x1 y3 L x7-xa*y3/hd2 y3 L x7-xa*y2/hd2 y2 L x1 y2 Z
 text: x1 y1 x8 y4
 sites: x8 (y1+y2)/2 x8 (y3+y4)/2 (w-lx+w-rx)/2 (h-ly+h-ry)/2 x1 (y1+y2)/2 x1 (y3+y4)/2 (lx+rx)/2 (ly+ry)/2
chartX
 sites: none
 path edgeless: M l t L r t L r b L l b Z
 path none 10x10: M 0 0 L 10 10 M 0 10 L 10 0
chartPlus
 sites: none
 path edgeless: M l t L r t L r b L l b Z
 path none 10x10: M 5 0 L 5 10 M 0 5 L 10 5
chartStar
 sites: none
 path edgeless: M l t L r t L r b L l b Z
 path none 10x10: M 0 0 L 10 10 M 0 10 L 10 0 M 5 0 L 5 10
actionButtonBlank
 like rect
# The pictures on these are the same in every box, only larger or smaller.
 sites: r vc hc b l vc hc t
actionButtonHome
 path edgeless: M l t L r t L r b L l b Z M hc vc-ss*8102/21600 L hc-ss*8100/21600 vc L hc-ss*6075/21600 vc L hc-ss*6075/21600 vc+ss*8098/21600 L hc+ss*6075/21600 vc+ss*8098/21600 L hc+ss*6075/21600 vc L hc+ss*8100/21600 vc L hc+ss*5063/21600 vc-ss*3037/21600 L hc+ss*5063/21600 vc-ss*7089/21600 L hc+ss*3038/21600 vc-ss*7089/21600 L hc+ss*3038/21600 vc-ss*5062/21600 Z
 path edgeless darker: M hc+ss*5063/21600 vc-ss*3037/21600 L hc+ss*5063/21600 vc-ss*7089/21600 L hc+ss*3038/21600 vc-ss*7089/21600 L hc+ss*3038/21600 vc-ss*5062/21600 Z M hc-ss*6075/21600 vc L hc-ss*6075/21600 vc+ss*8098/21600 L hc-ss*1011/21600 vc+ss*8098/21600 L hc-ss*1011/21600 vc+ss*4049/21600 L hc+ss*1014/21600 vc+ss*4049/21600 L hc+ss*1014/21600 vc+ss*8098/21600 L hc+ss*6075/21600 vc+ss*8098/21600 L hc+ss*6075/21600 vc Z
 path edgeless darken: M hc vc-ss*8102/21600 L hc-ss*8100/21600 vc L hc+ss*8100/21600 vc Z M hc-ss*1011/21600 vc+ss*4049/21600 L hc+ss*1014/21600 vc+ss*4049/21600 L hc+ss*1014/21600 vc+ss*8098/21600 L hc-ss*1011/21600 vc+ss*8098/21600 Z
 path none: M hc vc-ss*8102/21600 L hc+ss*3038/21600 vc-ss*5062/21600 L hc+ss*3038/21600 vc-ss*7089/21600 L hc+ss*5063/21600 vc-ss*7089/21600 L hc+ss*5063/21600 vc-ss*3037/21600 L hc+ss*8100/21600 vc L hc+ss*6075/21600 vc L hc+ss*6075/21600 vc+ss*8098/21600 L hc-ss*6075/21600 vc+ss*8098/21600 L hc-ss*6075/21600 vc L hc-ss*8100/21600 vc Z M hc+ss*3038/21600 vc-ss*5062/21600 L hc+ss*5063/21600 vc-ss*3037/21600 M hc+ss*6075/21600 vc L hc-ss*6075/21600 vc M hc-ss*1011/21600 vc+ss*8098/21600 L hc-ss*1011/21600 vc+ss*4049/21600 L hc+ss*1014/21600 vc+ss*4049/21600 L hc+ss*1014/21600 vc+ss*8098/21600
 path none: M l b L r b L r t L l t Z
 sites: r vc hc b l vc hc t
actionButtonHelp
 path edgeless: M l t L r t L r b L l b Z M hc-ss*4629/21600 vc-ss*3473/21600 C hc-ss*4629/21600 vc-ss*6027/21600 hc-ss*2557/21600 vc-ss*8102/21600 hc vc-ss*8102/21600 C hc+ss*2554/21600 vc-ss*8102/21600 hc+ss*4626/21600 vc-ss*6027/21600 hc+ss*4626/21600 vc-ss*3473/21600 C hc+ss*4626/21600 vc-ss*1554/21600 hc+ss*3592/21600 vc hc+ss*2313/21600 vc C hc+ss*1674/21600 vc hc+ss*1156/21600 vc+ss*777/21600 hc+ss*1156/21600 vc+ss*1736/21600 L hc+ss*1156/21600 vc+ss*4049/21600 L hc-ss*1160/21600 vc+ss*4049/21600 L hc-ss*1160/21600 vc+ss*1736/21600 C hc-ss*1160/21600 vc-ss*182/21600 hc-ss*122/21600 vc-ss*1736/21600 hc+ss*1156/21600 vc-ss*1736/21600 C hc+ss*1796/21600 vc-ss*1736/21600 hc+ss*2313/21600 vc-ss*2514/21600 hc+ss*2313/21600 vc-ss*3473/21600 C hc+ss*2313/21600 vc-ss*4751/21600 hc+ss*1276/21600 vc-ss*5785/21600 hc vc-ss*5785/21600 C hc-ss*1279/21600 vc-ss*5785/21600 hc-ss*2316/21600 vc-ss*4751/21600 hc-ss*2316/21600 vc-ss*3473/21600 Z M hc vc+ss*4629/21600 C hc+ss*956/21600 vc+ss*4629/21600 hc+ss*1733/21600 vc+ss*5406/21600 hc+ss*1733/21600 vc+ss*6365/21600 C hc+ss*1733/21600 vc+ss*7324/21600 hc+ss*956/21600 vc+ss*8102/21600 hc vc+ss*8102/21600 C hc-ss*959/21600 vc+ss*8102/21600 hc-ss*1736/21600 vc+ss*7324/21600 hc-ss*1736/21600 vc+ss*6365/21600 C hc-ss*1736/21600 vc+ss*5406/21600 hc-ss*959/21600 vc+ss*4629/21600 hc vc+ss*4629/21600 Z
 path edgeless darken: M hc-ss*4629/21600 vc-ss*3473/21600 C hc-ss*4629/21600 vc-ss*6027/21600 hc-ss*2557/21600 vc-ss*8102/21600 hc vc-ss*8102/21600 C hc+ss*2554/21600 vc-ss*8102/21600 hc+ss*4626/21600 vc-ss*6027/21600 hc+ss*4626/21600 vc-ss*3473/21600 C hc+ss*4626/21600 vc-ss*1554/21600 hc+ss*3592/21600 vc hc+ss*2313/21600 vc C hc+ss*1674/21600 vc hc+ss*1156/21600 vc+ss*777/21600 hc+ss*1156/21600 vc+ss*1736/21600 L hc+ss*1156/21600 vc+ss*4049/21600 L hc-ss*1160/21600 vc+ss*4049/21600 L hc-ss*1160/21600 vc+ss*1736/21600 C hc-ss*1160/21600 vc-ss*182/21600 hc-ss*122/21600 vc-ss*1736/21600 hc+ss*1156/21600 vc-ss*1736/21600 C hc+ss*1796/21600 vc-ss*1736/21600 hc+ss*2313/21600 vc-ss*2514/21600 hc+ss*2313/21600 vc-ss*3473/21600 C hc+ss*2313/21600 vc-ss*4751/21600 hc+ss*1276/21600 vc-ss*5785/21600 hc vc-ss*5785/21600 C hc-ss*1279/21600 vc-ss*5785/21600 hc-ss*2316/21600 vc-ss*4751/21600 hc-ss*2316/21600 vc-ss*3473/21600 Z M hc vc+ss*4629/21600 C hc+ss*956/21600 vc+ss*4629/21600 hc+ss*1733/21600 vc+ss*5406/21600 hc+ss*1733/21600 vc+ss*6365/21600 C hc+ss*1733/21600 vc+ss*7324/21600 hc+ss*956/21600 vc+ss*8102/21600 hc vc+ss*8102/21600 C hc-ss*959/21600 vc+ss*8102/21600 hc-ss*1736/21600 vc+ss*7324/21600 hc-ss*1736/21600 vc+ss*6365/21600 C hc-ss*1736/21600 vc+ss*5406/21600 hc-ss*959/21600 vc+ss*4629/21600 hc vc+ss*4629/21600 Z
 path none: M hc-ss*4629/21600 vc-ss*3473/21600 C hc-ss*4629/21600 vc-ss*6027/21600 hc-ss*2557/21600 vc-ss*8102/21600 hc vc-ss*8102/21600 C hc+ss*2554/21600 vc-ss*8102/21600 hc+ss*4626/21600 vc-ss*6027/21600 hc+ss*4626/21600 vc-ss*3473/21600 C hc+ss*4626/21600 vc-ss*1554/21600 hc+ss*3592/21600 vc hc+ss*2313/21600 vc C hc+ss*1674/21600 vc hc+ss*1156/21600 vc+ss*777/21600 hc+ss*1156/21600 vc+ss*1736/21600 L hc+ss*1156/21600 vc+ss*4049/21600 L hc-ss*1160/21600 vc+ss*4049/21600 L hc-ss*1160/21600 vc+ss*1736/21600 C hc-ss*1160/21600 vc-ss*182/21600 hc-ss*122/21600 vc-ss*1736/21600 hc+ss*1156/21600 vc-ss*1736/21600 C hc+ss*1796/21600 vc-ss*1736/21600 hc+ss*2313/21600 vc-ss*2514/21600 hc+ss*2313/21600 vc-ss*3473/21600 C hc+ss*2313/21600 vc-ss*4751/21600 hc+ss*1276/21600 vc-ss*5785/21600 hc vc-ss*5785/21600 C hc-ss*1279/21600 vc-ss*5785/21600 hc-ss*2316/21600 vc-ss*4751/21600 hc-ss*2316/21600 vc-ss*3473/21600 Z M hc vc+ss*4629/21600 C hc+ss*956/21600 vc+ss*4629/21600 hc+ss*1733/21600 vc+ss*5406/21600 hc+ss*1733/21600 vc+ss*6365/21600 C hc+ss*1733/21600 vc+ss*7324/21600 hc+ss*956/21600 vc+ss*8102/21600 hc vc+ss*8102/21600 C hc-ss*959/21600 vc+ss*8102/21600 hc-ss*1736/21600 vc+ss*7324/21600 hc-ss*1736/21600 vc+ss*6365/21600 C hc-ss*1736/21600 vc+ss*5406/21600 hc-ss*959/21600 vc+ss*4629/21600 hc vc+ss*4629/21600 Z
 path none: M l b L r b L r t L l t Z
 sites: r vc hc b l vc hc t
actionButtonInformation
 path edgeless: M l t L r t L r b L l b Z M hc vc-ss*8102/21600 C hc+ss*4474/21600 vc-ss*8102/21600 hc+ss*8100/21600 vc-ss*4472/21600 hc+ss*8100/21600 vc C hc+ss*8100/21600 vc+ss*4472/21600 hc+ss*4474/21600 vc+ss*8102/21600 hc vc+ss*8102/21600 C hc-ss*4474/21600 vc+ss*8102/21600 hc-ss*8100/21600 vc+ss*4472/21600 hc-ss*8100/21600 vc C hc-ss*8100/21600 vc-ss*4472/21600 hc-ss*4474/21600 vc-ss*8102/21600 hc vc-ss*8102/21600 Z
 path edgeless darken: M hc vc-ss*8102/21600 C hc+ss*4474/21600 vc-ss*8102/21600 hc+ss*8100/21600 vc-ss*4472/21600 hc+ss*8100/21600 vc C hc+ss*8100/21600 vc+ss*4472/21600 hc+ss*4474/21600 vc+ss*8102/21600 hc vc+ss*8102/21600 C hc-ss*4474/21600 vc+ss*8102/21600 hc-ss*8100/21600 vc+ss*4472/21600 hc-ss*8100/21600 vc C hc-ss*8100/21600 vc-ss*4472/21600 hc-ss*4474/21600 vc-ss*8102/21600 hc vc-ss*8102/21600 Z M hc vc-ss*7594/21600 C hc+ss*838/21600 vc-ss*7594/21600 hc+ss*1518/21600 vc-ss*6914/21600 hc+ss*1518/21600 vc-ss*6074/21600 C hc+ss*1518/21600 vc-ss*5237/21600 hc+ss*838/21600 vc-ss*4557/21600 hc vc-ss*4557/21600 C hc-ss*838/21600 vc-ss*4557/21600 hc-ss*1518/21600 vc-ss*5237/21600 hc-ss*1518/21600 vc-ss*6074/21600 C hc-ss*1518/21600 vc-ss*6914/21600 hc-ss*838/21600 vc-ss*7594/21600 hc vc-ss*7594/21600 M hc-ss*3038/21600 vc-ss*3037/21600 L hc-ss*3038/21600 vc-ss*2025/21600 L hc-ss*1518/21600 vc-ss*2025/21600 L hc-ss*1518/21600 vc+ss*5062/21600 L hc-ss*3038/21600 vc+ss*5062/21600 L hc-ss*3038/21600 vc+ss*6074/21600 L hc+ss*3038/21600 vc+ss*6074/21600 L hc+ss*3038/21600 vc+ss*5062/21600 L hc+ss*1518/21600 vc+ss*5062/21600 L hc+ss*1518/21600 vc-ss*3037/21600 Z
 path edgeless lighten: M hc vc-ss*7594/21600 C hc+ss*838/21600 vc-ss*7594/21600 hc+ss*1518/21600 vc-ss*6914/21600 hc+ss*1518/21600 vc-ss*6074/21600 C hc+ss*1518/21600 vc-ss*5237/21600 hc+ss*838/21600 vc-ss*4557/21600 hc vc-ss*4557/21600 C hc-ss*838/21600 vc-ss*4557/21600 hc-ss*1518/21600 vc-ss*5237/21600 hc-ss*1518/21600 vc-ss*6074/21600 C hc-ss*1518/21600 vc-ss*6914/21600 hc-ss*838/21600 vc-ss*7594/21600 hc vc-ss*7594/21600 M hc-ss*3038/21600 vc-ss*3037/21600 L hc+ss*1518/21600 vc-ss*3037/21600 L hc+ss*1518/21600 vc+ss*5062/21600 L hc+ss*3038/21600 vc+ss*5062/21600 L hc+ss*3038/21600 vc+ss*6074/21600 L hc-ss*3038/21600 vc+ss*6074/21600 L hc-ss*3038/21600 vc+ss*5062/21600 L hc-ss*1518/21600 vc+ss*5062/21600 L hc-ss*1518/21600 vc-ss*2025/21600 L hc-ss*3038/21600 vc-ss*2025/21600 Z
 path none: M hc vc-ss*8102/21600 C hc+ss*4474/21600 vc-ss*8102/21600 hc+ss*8100/21600 vc-ss*4472/21600 hc+ss*8100/21600 vc C hc+ss*8100/21600 vc+ss*4472/21600 hc+ss*4474/21600 vc+ss*8102/21600 hc vc+ss*8102/21600 C hc-ss*4474/21600 vc+ss*8102/21600 hc-ss*8100/21600 vc+ss*4472/21600 hc-ss*8100/21600 vc C hc-ss*8100/21600 vc-ss*4472/21600 hc-ss*4474/21600 vc-ss*8102/21600 hc vc-ss*8102/21600 Z M hc vc-ss*7594/21600 C hc+ss*838/21600 vc-ss*7594/21600 hc+ss*1518/21600 vc-ss*6914/21600 hc+ss*1518/21600 vc-ss*6074/21600 C hc+ss*1518/21600 vc-ss*5237/21600 hc+ss*838/21600 vc-ss*4557/21600 hc vc-ss*4557/21600 C hc-ss*838/21600 vc-ss*4557/21600 hc-ss*1518/21600 vc-ss*5237/21600 hc-ss*1518/21600 vc-ss*6074/21600 C hc-ss*1518/21600 vc-ss*6914/21600 hc-ss*838/21600 vc-ss*7594/21600 hc vc-ss*7594/21600 M hc-ss*3038/21600 vc-ss*3037/21600 L hc+ss*1518/21600 vc-ss*3037/21600 L hc+ss*1518/21600 vc+ss*5062/21600 L hc+ss*3038/21600 vc+ss*5062/21600 L hc+ss*3038/21600 vc+ss*6074/21600 L hc-ss*3038/21600 vc+ss*6074/21600 L hc-ss*3038/21600 vc+ss*5062/21600 L hc-ss*1518/21600 vc+ss*5062/21600 L hc-ss*1518/21600 vc-ss*2025/21600 L hc-ss*3038/21600 vc-ss*2025/21600 Z
 path none: M l b L r b L r t L l t Z
 sites: r vc hc b l vc hc t
actionButtonBackPrevious
 path edgeless: M l t L r t L r b L l b Z M hc-ss*8099/21600 vc L hc+ss*8099/21600 vc-ss*8099/21600 L hc+ss*8099/21600 vc+ss*8099/21600 Z
 path edgeless darken: M hc-ss*8099/21600 vc L hc+ss*8099/21600 vc-ss*8099/21600 L hc+ss*8099/21600 vc+ss*8099/21600 Z
 path none: M hc-ss*8099/21600 vc L hc+ss*8099/21600 vc-ss*8099/21600 L hc+ss*8099/21600 vc+ss*8099/21600 Z
 path none: M l b L r b L r t L l t Z
 sites: r vc hc b l vc hc t
actionButtonForwardNext
 path edgeless: M l t L r t L r b L l b Z M hc+ss*8101/21600 vc L hc-ss*8098/21600 vc-ss*8099/21600 L hc-ss*8098/21600 vc+ss*8099/21600 Z
 path edgeless darken: M hc+ss*8101/21600 vc L hc-ss*8098/21600 vc-ss*8099/21600 L hc-ss*8098/21600 vc+ss*8099/21600 Z
 path none: M hc+ss*8101/21600 vc L hc-ss*8098/21600 vc+ss*8099/21600 L hc-ss*8098/21600 vc-ss*8099/21600 Z
 path none: M l b L r b L r t L l t Z
 sites: r vc hc b l vc hc t
actionButtonBeginning
 path edgeless: M l t L r t L r b L l b Z M hc-ss*4051/21600 vc L hc+ss*8099/21600 vc-ss*8099/21600 L hc+ss*8099/21600 vc+ss*8099/21600 Z M hc-ss*6077/21600 vc-ss*8099/21600 L hc-ss*8099/21600 vc-ss*8099/21600 L hc-ss*8099/21600 vc+ss*8099/21600 L hc-ss*6077/21600 vc+ss*8099/21600 Z
 path edgeless darken: M hc-ss*4051/21600 vc L hc+ss*8099/21600 vc-ss*8099/21600 L hc+ss*8099/21600 vc+ss*8099/21600 Z M hc-ss*6077/21600 vc-ss*8099/21600 L hc-ss*8099/21600 vc-ss*8099/21600 L hc-ss*8099/21600 vc+ss*8099/21600 L hc-ss*6077/21600 vc+ss*8099/21600 Z
 path none: M hc-ss*4051/21600 vc L hc+ss*8099/21600 vc-ss*8099/21600 L hc+ss*8099/21600 vc+ss*8099/21600 Z M hc-ss*6077/21600 vc-ss*8099/21600 L hc-ss*6077/21600 vc+ss*8099/21600 L hc-ss*8099/21600 vc+ss*8099/21600 L hc-ss*8099/21600 vc-ss*8099/21600 Z
 path none: M l b L r b L r t L l t Z
 sites: r vc hc b l vc hc t
actionButtonEnd
 path edgeless: M l t L r t L r b L l b Z M hc+ss*4050/21600 vc L hc-ss*8098/21600 vc-ss*8099/21600 L hc-ss*8098/21600 vc+ss*8099/21600 Z M hc+ss*6075/21600 vc-ss*8099/21600 L hc+ss*8101/21600 vc-ss*8099/21600 L hc+ss*8101/21600 vc+ss*8099/21600 L hc+ss*6075/21600 vc+ss*8099/21600 Z
 path edgeless darken: M hc+ss*4050/21600 vc L hc-ss*8098/21600 vc-ss*8099/21600 L hc-ss*8098/21600 vc+ss*8099/21600 Z M hc+ss*6075/21600 vc-ss*8099/21600 L hc+ss*8101/21600 vc-ss*8099/21600 L hc+ss*8101/21600 vc+ss*8099/21600 L hc+ss*6075/21600 vc+ss*8099/21600 Z
 path none: M hc+ss*4050/21600 vc L hc-ss*8098/21600 vc+ss*8099/21600 L hc-ss*8098/21600 vc-ss*8099/21600 Z M hc+ss*6075/21600 vc-ss*8099/21600 L hc+ss*8101/21600 vc-ss*8099/21600 L hc+ss*8101/21600 vc+ss*8099/21600 L hc+ss*6075/21600 vc+ss*8099/21600 Z
 path none: M l b L r b L r t L l t Z
 sites: r vc hc b l vc hc t
actionButtonReturn
 path edgeless: M l t L r t L r b L l b Z M hc+ss*8099/21600 vc-ss*4051/21600 L hc+ss*4048/21600 vc-ss*8099/21600 L hc vc-ss*4051/21600 L hc+ss*2024/21600 vc-ss*4051/21600 L hc+ss*2024/21600 vc+ss*2027/21600 C hc+ss*2024/21600 vc+ss*3146/21600 hc+ss*1119/21600 vc+ss*4051/21600 hc vc+ss*4051/21600 L hc-ss*2024/21600 vc+ss*4051/21600 C hc-ss*3143/21600 vc+ss*4051/21600 hc-ss*4051/21600 vc+ss*3146/21600 hc-ss*4051/21600 vc+ss*2027/21600 L hc-ss*4051/21600 vc-ss*4051/21600 L hc-ss*8099/21600 vc-ss*4051/21600 L hc-ss*8099/21600 vc+ss*2027/21600 C hc-ss*8099/21600 vc+ss*5380/21600 hc-ss*5380/21600 vc+ss*8102/21600 hc-ss*2024/21600 vc+ss*8102/21600 L hc vc+ss*8102/21600 C hc+ss*3352/21600 vc+ss*8102/21600 hc+ss*6075/21600 vc+ss*5380/21600 hc+ss*6075/21600 vc+ss*2027/21600 L hc+ss*6075/21600 vc-ss*4051/21600 Z
 path edgeless darken: M hc+ss*8099/21600 vc-ss*4051/21600 L hc+ss*4048/21600 vc-ss*8099/21600 L hc vc-ss*4051/21600 L hc+ss*2024/21600 vc-ss*4051/21600 L hc+ss*2024/21600 vc+ss*2027/21600 C hc+ss*2024/21600 vc+ss*3146/21600 hc+ss*1119/21600 vc+ss*4051/21600 hc vc+ss*4051/21600 L hc-ss*2024/21600 vc+ss*4051/21600 C hc-ss*3143/21600 vc+ss*4051/21600 hc-ss*4051/21600 vc+ss*3146/21600 hc-ss*4051/21600 vc+ss*2027/21600 L hc-ss*4051/21600 vc-ss*4051/21600 L hc-ss*8099/21600 vc-ss*4051/21600 L hc-ss*8099/21600 vc+ss*2027/21600 C hc-ss*8099/21600 vc+ss*5380/21600 hc-ss*5380/21600 vc+ss*8102/21600 hc-ss*2024/21600 vc+ss*8102/21600 L hc vc+ss*8102/21600 C hc+ss*3352/21600 vc+ss*8102/21600 hc+ss*6075/21600 vc+ss*5380/21600 hc+ss*6075/21600 vc+ss*2027/21600 L hc+ss*6075/21600 vc-ss*4051/21600 Z
 path none: M hc+ss*8099/21600 vc-ss*4051/21600 L hc+ss*6075/21600 vc-ss*4051/21600 L hc+ss*6075/21600 vc+ss*2027/21600 C hc+ss*6075/21600 vc+ss*5380/21600 hc+ss*3352/21600 vc+ss*8102/21600 hc vc+ss*8102/21600 L hc-ss*2024/21600 vc+ss*8102/21600 C hc-ss*5380/21600 vc+ss*8102/21600 hc-ss*8099/21600 vc+ss*5380/21600 hc-ss*8099/21600 vc+ss*2027/21600 L hc-ss*8099/21600 vc-ss*4051/21600 L hc-ss*4051/21600 vc-ss*4051/21600 L hc-ss*4051/21600 vc+ss*2027/21600 C hc-ss*4051/21600 vc+ss*3146/21600 hc-ss*3143/21600 vc+ss*4051/21600 hc-ss*2024/21600 vc+ss*4051/21600 L hc vc+ss*4051/21600 C hc+ss*1119/21600 vc+ss*4051/21600 hc+ss*2024/21600 vc+ss*3146/21600 hc+ss*2024/21600 vc+ss*2027/21600 L hc+ss*2024/21600 vc-ss*4051/21600 L hc vc-ss*4051/21600 L hc+ss*4048/21600 vc-ss*8099/21600 Z
 path none: M l b L r b L r t L l t Z
 sites: r vc hc b l vc hc t
actionButtonDocument
 path edgeless: M l t L r t L r b L l b Z M hc-ss*6074/21600 vc-ss*8099/21600 L hc+ss*2026/21600 vc-ss*8099/21600 L hc+ss*6077/21600 vc-ss*4051/21600 L hc+ss*6077/21600 vc+ss*8102/21600 L hc-ss*6074/21600 vc+ss*8102/21600 Z
 path edgeless darker: M hc-ss*6074/21600 vc-ss*8099/21600 L hc+ss*2026/21600 vc-ss*8099/21600 L hc+ss*2026/21600 vc-ss*4051/21600 L hc+ss*6077/21600 vc-ss*4051/21600 L hc+ss*6077/21600 vc+ss*8102/21600 L hc-ss*6074/21600 vc+ss*8102/21600 Z
 path edgeless darken: M hc+ss*2026/21600 vc-ss*8099/21600 L hc+ss*2026/21600 vc-ss*4051/21600 L hc+ss*6077/21600 vc-ss*4051/21600 Z
 path none: M hc-ss*6074/21600 vc-ss*8099/21600 L hc+ss*2026/21600 vc-ss*8099/21600 L hc+ss*6077/21600 vc-ss*4051/21600 L hc+ss*6077/21600 vc+ss*8102/21600 L hc-ss*6074/21600 vc+ss*8102/21600 Z M hc+ss*6077/21600 vc-ss*4051/21600 L hc+ss*2026/21600 vc-ss*4051/21600 L hc+ss*2026/21600 vc-ss*8099/21600
 path none: M l b L r b L r t L l t Z
 sites: r vc hc b l vc hc t
actionButtonSound
 path edgeless: M l t L r t L r b L l b Z M hc-ss*8102/21600 vc-ss*3036/21600 L hc-ss*8102/21600 vc+ss*3039/21600 L hc-ss*3039/21600 vc+ss*3039/21600 L hc+ss*2024/21600 vc+ss*8102/21600 L hc+ss*2024/21600 vc-ss*8099/21600 L hc-ss*3039/21600 vc-ss*3036/21600 Z
 path edgeless darken: M hc-ss*8102/21600 vc-ss*3036/21600 L hc-ss*8102/21600 vc+ss*3039/21600 L hc-ss*3039/21600 vc+ss*3039/21600 L hc+ss*2024/21600 vc+ss*8102/21600 L hc+ss*2024/21600 vc-ss*8099/21600 L hc-ss*3039/21600 vc-ss*3036/21600 Z
 path none: M hc-ss*8102/21600 vc-ss*3036/21600 L hc-ss*3039/21600 vc-ss*3036/21600 L hc+ss*2024/21600 vc-ss*8099/21600 L hc+ss*2024/21600 vc+ss*8102/21600 L hc-ss*3039/21600 vc+ss*3039/21600 L hc-ss*8102/21600 vc+ss*3039/21600 Z M hc+ss*4048/21600 vc-ss*3036/21600 L hc+ss*8099/21600 vc-ss*6075/21600 M hc+ss*4048/21600 vc L hc+ss*8099/21600 vc M hc+ss*4048/21600 vc+ss*3039/21600 L hc+ss*8099/21600 vc+ss*6075/21600
 path none: M l b L r b L r t L l t Z
 sites: r vc hc b l vc hc t
actionButtonMovie
 path edgeless: M l t L r t L r b L l b Z M hc-ss*8101/21600 vc-ss*4139/21600 L hc-ss*8101/21600 vc-ss*934/21600 L hc-ss*7007/21600 vc-ss*934/21600 L hc-ss*6672/21600 vc-ss*1300/21600 L hc-ss*6356/21600 vc-ss*1300/21600 L hc-ss*6356/21600 vc+ss*3594/21600 L hc+ss*4657/21600 vc+ss*3594/21600 L hc+ss*4657/21600 vc+ss*1908/21600 L hc+ss*6403/21600 vc+ss*1908/21600 L hc+ss*7346/21600 vc+ss*2836/21600 L hc+ss*8101/21600 vc+ss*2836/21600 L hc+ss*8101/21600 vc-ss*3127/21600 L hc+ss*7346/21600 vc-ss*3127/21600 L hc+ss*6694/21600 vc-ss*2481/21600 L hc+ss*4657/21600 vc-ss*2481/21600 L hc+ss*4657/21600 vc-ss*3127/21600 L hc+ss*4018/21600 vc-ss*3804/21600 L hc-ss*6672/21600 vc-ss*3804/21600 L hc-ss*7007/21600 vc-ss*4139/21600 Z
 path edgeless darken: M hc-ss*8101/21600 vc-ss*4139/21600 L hc-ss*8101/21600 vc-ss*934/21600 L hc-ss*7007/21600 vc-ss*934/21600 L hc-ss*6672/21600 vc-ss*1300/21600 L hc-ss*6356/21600 vc-ss*1300/21600 L hc-ss*6356/21600 vc+ss*3594/21600 L hc+ss*4657/21600 vc+ss*3594/21600 L hc+ss*4657/21600 vc+ss*1908/21600 L hc+ss*6403/21600 vc+ss*1908/21600 L hc+ss*7346/21600 vc+ss*2836/21600 L hc+ss*8101/21600 vc+ss*2836/21600 L hc+ss*8101/21600 vc-ss*3127/21600 L hc+ss*7346/21600 vc-ss*3127/21600 L hc+ss*6694/21600 vc-ss*2481/21600 L hc+ss*4657/21600 vc-ss*2481/21600 L hc+ss*4657/21600 vc-ss*3127/21600 L hc+ss*4018/21600 vc-ss*3804/21600 L hc-ss*6672/21600 vc-ss*3804/21600 L hc-ss*7007/21600 vc-ss*4139/21600 Z
 path none: M hc-ss*8101/21600 vc-ss*4139/21600 L hc-ss*7007/21600 vc-ss*4139/21600 L hc-ss*6672/21600 vc-ss*3804/21600 L hc+ss*4018/21600 vc-ss*3804/21600 L hc+ss*4657/21600 vc-ss*3127/21600 L hc+ss*4657/21600 vc-ss*2481/21600 L hc+ss*6694/21600 vc-ss*2481/21600 L hc+ss*7346/21600 vc-ss*3127/21600 L hc+ss*8101/21600 vc-ss*3127/21600 L hc+ss*8101/21600 vc+ss*2836/21600 L hc+ss*7346/21600 vc+ss*2836/21600 L hc+ss*6403/21600 vc+ss*1908/21600 L hc+ss*4657/21600 vc+ss*1908/21600 L hc+ss*4657/21600 vc+ss*3594/21600 L hc-ss*6356/21600 vc+ss*3594/21600 L hc-ss*6356/21600 vc-ss*1300/21600 L hc-ss*6672/21600 vc-ss*1300/21600 L hc-ss*7007/21600 vc-ss*934/21600 L hc-ss*8101/21600 vc-ss*934/21600 Z
 path none: M l b L r b L r t L l t Z
 sites: r vc hc b l vc hc t
funnel
 o = at2(cos(wd2,480000),sin(hd4,480000))
 s = cd2-o
 g = h/16
 d = ss/20
 path: M hc+cat2(wd2,cos(hd4,s),sin(wd2,s)) hd4+sat2(hd4,cos(hd4,s),sin(wd2,s)) A wd2 hd4 s cd2+2*o L hc+cat2(wd8,cos(g,o),sin(wd8,o)) b-g+sat2(g,cos(g,o),sin(wd8,o)) A wd8 g o cd2-2*o Z M d hd4 A wd2-d hd4-d cd2 -cd Z
 sites: none
cornerTabs
 d = mod(w,h,0)/20
 path: M l t L d t L l d Z M l b-d L d b L l b Z M r-d t L r t L r d Z M r b-d L r b L r-d b Z
 text: d d r-d b-d
 sites: l t l d l b-d l b d t r-d t d b r-d b r t r d r b-d r b
squareTabs
 d = mod(w,h,0)/20
 path: M l t L d t L d d L l d Z M l b-d L d b-d L d b L l b Z M r-d t L r t L r d L r-d d Z M r-d b-d L r b-d L r b L r-d b Z
 text: d d r-d b-d
 sites: l t l d l b-d l b d d d b-d d t r-d t d b r-d b r t r d r b-d r b r-d d r-d b-d
plaqueTabs
 d = mod(w,h,0)/20
 path: M l t L d t A d d 0 cd4 Z M l b-d A d d tcd4 cd4 L l b Z M r d A d d cd4 cd4 L r t Z M r-d b A d d cd2 cd4 L r b Z
 text: d d r-d b-d
 sites: l t l d l b-d l b d t r-d t d b r-d b r t r d r b-d r b
swooshArrow adj1=25000 adj2=16667
 d1 = h*pin(1,adj1,75000)/100000
 d2 = ss*pin(0,adj2,70000*w/ss)/100000
 a = cd4/14
 xb = r-d2
 yb = ssd8
 dx = tan(ssd8,a)
 xc = xb-dx
 yf = yb+d1
 xf = xb+tan(d1,a)
 xe = xf+dx
 ye = yf+ssd8
 yd = ye/2-h/20
 path: M l b Q wd6 hd3 xb yb L xc t L r yd L xe ye L xf yf Q wd4 yf+h/12 l b Z
 sites: l b xc t r yd xe ye
gear6 adj1=15000 adj2=3526
 gear: 6 19800000 pin(0,adj1,20000) pin(0,adj2,5358)
gear9 adj1=10000 adj2=1763
 gear: 9 18600000 pin(0,adj1,20000) pin(0,adj2,2679)
circularArrow adj1=12500 adj2=1142319 adj3=20457681 adj4=10800000 adj5=12500
 round: 1 adj1 adj2 adj3 adj4 adj5
leftCircularArrow adj1=12500 adj2=1142319 adj3=1142319 adj4=10800000 adj5=12500
 round: -1 adj1 adj2 adj3 adj4 adj5
leftRightCircularArrow adj1=12500 adj2=1142319 adj3=20457681 adj4=11942319 adj5=12500
 round: 2 adj1 adj2 adj3 adj4 adj5
""";
}
