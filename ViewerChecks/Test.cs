using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

class Test {
    static PictureView view;
    static Image image;
    static double dx,dy;
    static void Check(bool ok,string label) { if(!ok) throw new Exception(label); }
    static void Near(double a,double b,string label) { Check(Math.Abs(a-b)<0.51,label+" "+a+" vs "+b); }
    static Rect Bounds(){
        return new Rect(Canvas.GetLeft(image)*dx,Canvas.GetTop(image)*dy,image.Width*dx,image.Height*dy);
    }
    static void Zoom(double x,double y,double n){
        Rect a=Bounds();
        view.ZoomAt(new Point(x/dx,y/dy),n);
        Rect b=Bounds();
        Near(b.X+(x-a.X)*b.Width/a.Width,x,"anchor X");
        Near(b.Y+(y-a.Y)*b.Height/a.Height,y,"anchor Y");
    }
    static void Run(int width,int height,int w,int h){
        var p=new HwndSourceParameters("Layout test",w,h);
        p.WindowStyle=unchecked((int)0x80000000);
        using(var hwnd=new HwndSource(p)){
            view=new PictureView();
            hwnd.RootVisual=view;
            image=(Image)view.Children[0];
            var dpi=hwnd.CompositionTarget.TransformToDevice;
            dx=dpi.M11;dy=dpi.M22;
            var size=new Size(w/dx,h/dy);
            view.Measure(size);view.Arrange(new Rect(size));view.UpdateLayout();
            var preview=BitmapSource.Create(400,200,96,96,PixelFormats.Bgra32,null,new int[400*200],1600);
            var decoded=new DecodedImage(preview,width,height);
            view.Show(decoded);
            Rect fit=Bounds();
            Check(fit.Width<=w && fit.Height<=h && (fit.Width==w || fit.Height==h),"fit");
            double x=fit.Left+fit.Width*.94,y=fit.Top+fit.Height*.18;
            Zoom(x,y,1);
            Check(view.NeedsFullSize,"preview upgrade");
            Rect zoomed=Bounds();
            Near(zoomed.Width,fit.Width*1.2,"scale");
            view.Show(decoded);
            Check(Bounds()==zoomed,"load retains zoom");
            Zoom(x,y,-1);
            Near(Bounds().Width,fit.Width,"reverse");
            Zoom(x,y,-2.5);
            Zoom(x,y,2.5);
            RightClick(1);RightClick(2);
            Rect fill=Bounds();
            Check(fill.Width>=w && fill.Height>=h && (fill.Width==w || fill.Height==h),"fill");
            Near(fill.X,(w-fill.Width)/2,"fill x");
            Near(fill.Y,(h-fill.Height)/2,"fill y");
            Near(fill.Width,width*Math.Max((double)w/width,(double)h/height),"aspect");
            RightClick(3);RightClick(4);
            Check(Bounds()==fit,"toggle back");
            RightClick(1);
            RightClick(2,true);
            Check(Bounds()!=fill && Bounds()!=fit,"wheel should suppress double click");
            view.ZoomAt(new Point(0,0),10000);
            Check(Bounds().Width<width*100,"max");
            view.ZoomAt(new Point(0,0),-10000);
            Check(Bounds().Width>0,"min");
            view.Reset();view.Show(decoded);
            Check(Bounds()==fit,"reset");
            Console.WriteLine("{0}x{1} => {2}x{3}: fit {4}, fill {5}, cursor OK",width,height,w,h,fit,fill);
            hwnd.RootVisual=null;
        }
    }
    static void RightClick(int count,bool zoom=false){
        var args=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Right);
        typeof(MouseButtonEventArgs).GetProperty("ClickCount").SetValue(args,count,null);
        args.RoutedEvent=UIElement.MouseRightButtonDownEvent;
        view.RaiseEvent(args);
        if(zoom) view.ZoomAt(new Point(120,120),1);
        var up=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Right);
        up.RoutedEvent=UIElement.MouseRightButtonUpEvent;
        view.RaiseEvent(up);
    }
    [STAThread] static int Main(){
        try{
            Run(3840,2160,3440,1440);
            Run(2160,3840,3440,1440);
            Run(3840,2160,1920,1080);
            Run(4000,1000,1920,1080);
            Run(800,600,1920,1080);
            NavigationChecks.Run();
            return 0;
        }catch(Exception e){Console.WriteLine(e);return 1;}
    }
}
