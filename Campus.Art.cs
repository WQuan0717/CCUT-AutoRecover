using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace CcutRecovery {
    // Logical vector coordinates, shared by the Windows resources, tray and forms.
    internal static class Art {
        public static bool Dark=SystemDark();
        public static bool SystemDark(){
            try{return Convert.ToInt32(Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1))==0;}catch{return false;}
        }
        public static Color Ink {get{return C(Dark?0xE0EFEB:0x213F42);}}
        public static Color Soft {get{return C(Dark?0xABC7BF:0x577174);}}
        public static Color Pine {get{return C(Dark?0x93D6C1:0x276C62);}}
        public static Color Paper {get{return C(Dark?0x101B1B:0xF5F8F6);}}
        public static Color Panel {get{return Dark?C(0x192A28):Color.White;}}
        public static Color Border {get{return C(Dark?0x344A46:0xDEE8E3);}}
        public static Color Mint {get{return C(Dark?0x25423C:0xE4F2EA);}}
        public static Color Gold {get{return C(Dark?0xF8C585:0xAA6824);}}
        public static Color C(int value) { return Color.FromArgb(255,(value>>16)&255,(value>>8)&255,value&255); }
        public static GraphicsPath Round(float x,float y,float w,float h,float r) {
            var path=new GraphicsPath(); float d=r*2;
            path.AddArc(x,y,d,d,180,90); path.AddArc(x+w-d,y,d,d,270,90);
            path.AddArc(x+w-d,y+h-d,d,d,0,90); path.AddArc(x,y+h-d,d,d,90,90);
            path.CloseFigure(); return path;
        }
        public static void Box(Graphics g,Color fill,float x,float y,float w,float h,float radius,Color? border=null) {
            using(var p=Round(x,y,w,h,radius)) {
                using(var b=new SolidBrush(fill))g.FillPath(b,p);
                if(border.HasValue)using(var pen=new Pen(border.Value))g.DrawPath(pen,p);
            }
        }
        static void Dot(Graphics g,Color color,float x,float y,float r) {
            using(var b=new SolidBrush(color))g.FillEllipse(b,x-r,y-r,r*2,r*2);
        }
        static void Poly(Graphics g,Color color,params float[] xy) {
            var points=new PointF[xy.Length/2];
            for(int i=0;i<points.Length;i++)points[i]=new PointF(xy[i*2],xy[i*2+1]);
            using(var b=new SolidBrush(color))g.FillPolygon(b,points);
        }
        public static Pen Stroke(Color color,float weight) {
            return new Pen(color,weight){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round};
        }
        private static void Logo(Graphics g,bool tiny,int badge) {
            Color deep=C(0x205E59), roof=C(0x48887B), ivory=C(0xF5FBF3);
            using(var tile=Round(1,1,62,62,15))
            using(var sky=new LinearGradientBrush(new Rectangle(0,0,64,64),C(0xF8F8E8),C(0xC8E6DF),65f)){
                g.FillPath(sky,tile);
                var clip=g.Save();g.SetClip(tile);
                using(var field=new SolidBrush(C(0xA8D4C7)))g.FillEllipse(field,5,43,83,50);
                using(var field=new SolidBrush(C(0x85B9A7)))g.FillEllipse(field,-24,46,78,39);
                g.Restore(clip);
            }
            using(var p=Stroke(deep,tiny?5.4f:4.4f))g.DrawArc(p,7,10,50,50,228,84);
            using(var p=Stroke(roof,tiny?4.8f:4f))g.DrawArc(p,16,19,32,32,229,82);
            Dot(g,C(0xDF9448),32,29,tiny?3.7f:3.3f);
            Box(g,roof,10,41,44,12,2);
            Poly(g,deep,20,39,32,33,44,39,44,54,20,54);
            using(var p=Stroke(deep,3.2f))g.DrawLines(p,new[]{new PointF(18,40),new PointF(32,33),new PointF(46,40)});
            Box(g,ivory,27,41,10,12,5);
            using(var b=new SolidBrush(ivory))g.FillRectangle(b,27,47,10,5);
            if(!tiny)foreach(int x in new[]{13,47})Box(g,ivory,x,44,4,6,1);
            Box(g,deep,9,52,46,3.4f,1.6f);
            if(badge!=0){
                Dot(g,ivory,51,50,13);
                Dot(g,badge==1?C(0x5E7182):C(0xAC6422),51,50,10.5f);
                if(badge==1) { Box(g,Color.White,45,44,4,12,1);Box(g,Color.White,53,44,4,12,1); }
                else {Box(g,Color.White,49,43,4,8,1);Dot(g,Color.White,51,55,2);}
            }
        }
        public static Bitmap Mark(int size,int badge) {
            using(var big=new Bitmap(size*3,size*3)) {
                using(var g=Graphics.FromImage(big)){
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    g.ScaleTransform(big.Width/64f,big.Height/64f); Logo(g,size<=24,badge);
                }
                var bitmap=new Bitmap(size,size);
                using(var g=Graphics.FromImage(bitmap)){
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                    g.DrawImage(big,new Rectangle(0,0,size,size));
                }
                return bitmap;
            }
        }
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
        public static Icon AppIcon(int size,int badge) {
            using(var image=Mark(size,badge)){
                IntPtr handle=image.GetHicon();
                try { using(var icon=Icon.FromHandle(handle))return (Icon)icon.Clone(); }
                finally { DestroyIcon(handle); }
            }
        }
        static void Tree(Graphics g,float x,float y,float height,Color leaf) {
            using(var b=new SolidBrush(leaf))g.FillEllipse(b,x-height*.21f,y-height,height*.42f,height*.81f);
            using(var p=Stroke(C(0x477E72),1.2f))g.DrawLine(p,x,y-height*.54f,x,y);
        }
        static void Hall(Graphics g,int x,int y,int w,int h) {
            Box(g,C(0xFCF7DD),x,y,w,h,1);
            Poly(g,C(0x649789),x-4,y+2,x+5,y-7,x+w-6,y-7,x+w+4,y+2);
            for(int a=5;a<w-2;a+=8)for(int b=6;b<h-3;b+=11)Box(g,C(0x83A59A),x+a,y+b,3.5f,6,1);
        }
        public static void Landscape(Graphics g,int width,int height) {
            var s=g.Save();g.SetClip(new Rectangle(0,0,width,height));
            using(var sky=new LinearGradientBrush(new Rectangle(0,0,width,height),C(0xEDF6ED),C(0xD4ECEB),0f))
                g.FillRectangle(sky,0,0,width,height);
            float scale=height/144f;
            g.TranslateTransform(width-270*scale,0);g.ScaleTransform(scale,scale);
            Dot(g,C(0xF5D193),192,49,27);
            foreach(int[] cloud in new[]{new[]{52,41},new[]{206,58},new[]{224,29}}) {
                int x=cloud[0],y=cloud[1]; var c=C(0xF9FBF1);
                Dot(g,c,x+14,y-2,5);Dot(g,c,x+21,y-3,7);
                Box(g,c,x,y-3,42,4,2);
            }
            using(var p=Stroke(C(0x61918C),1.35f)){
                foreach(int[] bird in new[]{new[]{108,31},new[]{120,22},new[]{93,50}}) {
                    int x=bird[0],y=bird[1];
                    g.DrawBezier(p,x-5,y-2,x-2,y-2,x-1,y-1,x,y+1);
                    g.DrawBezier(p,x,y+1,x+1,y-2,x+3,y-3,x+6,y-3);
                }
            }
            Poly(g,C(0xC4E0D7),0,124,54,91,81,85,105,72,147,89,182,74,203,79,241,63,270,73,270,144,0,144);
            Poly(g,C(0xA4CEC0),0,140,58,116,108,94,145,105,188,84,225,97,270,86,270,144,0,144);
            Tree(g,210,122,47,C(0x83B4A1));Tree(g,227,122,57,C(0x6BA392));
            Hall(g,100,96,48,30);Hall(g,161,93,44,33);
            Box(g,C(0xE3CBA0),145,65,24,60,1);
            Box(g,C(0xFFF8E0),140,65,24,60,1);
            Poly(g,C(0x397869),135,67,152,44,172,67);
            Poly(g,C(0x5C9885),135,67,152,44,159,67);
            using(var p=Stroke(Pine,1.5f))g.DrawLine(p,152,45,152,39);
            Dot(g,C(0xE4A556),152,38,2.5f);
            using(var p=Stroke(Pine,2.2f)){g.DrawArc(p,144,30,16,16,230,80);g.DrawArc(p,138,24,28,28,230,80);}
            Dot(g,Pine,152,79,8);Dot(g,C(0xFFFBED),152,79,6.5f);
            using(var p=Stroke(Pine,1))g.DrawLines(p,new[]{new Point(152,75),new Point(152,79),new Point(155,81)});
            Box(g,C(0x709688),146,99,12,32,6);
            Box(g,C(0x75A594),137,91,34,3,1);
            Tree(g,100,127,49,C(0x6AA189));Tree(g,112,127,36,C(0x8EBA96));
            Tree(g,198,127,34,C(0x83AF85));Tree(g,243,128,51,C(0x548A7C));
            using(var b=new SolidBrush(C(0xA8CDA3)))g.FillEllipse(b,12,117,300,76);
            using(var b=new SolidBrush(C(0x78AF98)))g.FillEllipse(b,140,122,202,78);
            using(var b=new SolidBrush(C(0x90BFA9)))g.FillEllipse(b,0,127,154,56);
            Poly(g,C(0xFEF3CC),149,117,155,117,144,123,150,129,124,144,96,144,137,129,134,123);
            using(var fog=new LinearGradientBrush(new Rectangle(-2,0,94,144),C(0xE1F1EC),Color.FromArgb(0,C(0xE1F1EC)),0f))
                g.FillRectangle(fog,-1,0,92,144);
            g.Restore(s);
            if(Dark) {
                using(var veil=new LinearGradientBrush(new Rectangle(0,0,width,height),C(0x132725),Color.FromArgb(132,Paper),0f)){
                    veil.Blend=new Blend{Factors=new[]{0f,0.11f,1f},Positions=new[]{0f,.52f,1f}};
                    g.FillRectangle(veil,0,0,width,height);
                }
            }
        }
    }
}
