using System;
using System.Drawing;
using System.IO;
using System.Drawing.Drawing2D;
public class Badge {
 public static void Main(){
  using(var b=new Bitmap(64,64))using(var g=Graphics.FromImage(b)){
    g.SmoothingMode=SmoothingMode.AntiAlias;
    g.FillEllipse(new SolidBrush(Color.FromArgb(0,115,108)),1,1,62,62);
    using(var p=new Pen(Color.White,4)){
      g.DrawEllipse(p,13,13,38,38);g.DrawEllipse(p,23,13,18,38);g.DrawLine(p,14,32,50,32);
    }
    using(var fs=File.Create("net.ico"))Icon.FromHandle(b.GetHicon()).Save(fs);
  }
 }
}
