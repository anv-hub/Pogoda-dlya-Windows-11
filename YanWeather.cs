using System;
using System.IO;
using System.Net;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Device.Location;
using System.Globalization;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using Microsoft.Win32;
using System.Text;
class City {
 public string Name; public double Lat,Lon;
 public City(string n,double a,double b){Name=n;Lat=a;Lon=b;}
}
class WeatherClient : WebClient { protected override WebRequest GetWebRequest(Uri address){var r=base.GetWebRequest(address);r.Timeout=10000;var h=r as HttpWebRequest;if(h!=null)h.ReadWriteTimeout=10000;return r;} }
class WeatherForm : Form {
 const int WS_EX_TOOLWINDOW=0x80, WS_EX_NOACTIVATE=0x08000000, WS_EX_TRANSPARENT=0x20;
 [StructLayout(LayoutKind.Sequential)] struct RECT { public int L,T,R,B; }
 [DllImport("user32.dll")] static extern IntPtr FindWindow(string a,string b);
 [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out RECT r);
 [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
 [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
 [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int cx,int cy,uint flags);
 [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
 [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder b,int n);
 const string Attribution="City data: GeoNames (https://www.geonames.org/), CC BY 4.0; weather: Open-Meteo (https://open-meteo.com/), CC BY 4.0.";
 readonly string home=AppDomain.CurrentDomain.BaseDirectory;
 readonly List<City> cities = new List<City>();
 City city = new City("Определение города",double.NaN,double.NaN);
 double? temp; int code=3; bool day=true;
 DateTime weatherAt=DateTime.MinValue;
 bool busy; GeoCoordinateWatcher watcher;
 readonly System.Windows.Forms.Timer layout=new System.Windows.Forms.Timer(), fetch=new System.Windows.Forms.Timer();
 static readonly CultureInfo inv=CultureInfo.InvariantCulture;
 bool dark;
 string logPath;
 public WeatherForm(){
   Text="Ян — Погода"; FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false; TopMost=true; StartPosition=FormStartPosition.Manual;
   DoubleBuffered=true; BackColor=Color.Magenta; TransparencyKey=Color.Magenta; AutoScaleMode=AutoScaleMode.None;
   Size=new Size(220,40); logPath=Path.Combine(home,"status.txt");
   LoadCities();
   try { var p=File.ReadAllText(Path.Combine(home,"last-city.tsv"),Encoding.UTF8).Trim().Split('\t'); double a,b;if(p.Length==3 && double.TryParse(p[1],NumberStyles.Float,inv,out a)&&double.TryParse(p[2],NumberStyles.Float,inv,out b)) city=new City(p[0],a,b); } catch {}
   Shown += delegate { LayoutWeather(); layout.Interval=800; layout.Tick+=delegate{LayoutWeather();}; layout.Start(); fetch.Interval=600000; fetch.Tick+=delegate{RefreshWeather();}; fetch.Start(); RefreshWeather(); StartGeo(); };
   FormClosed += delegate{layout.Stop();fetch.Stop();if(watcher!=null){watcher.Stop();watcher.Dispose();}};
 }
 protected override bool ShowWithoutActivation { get {return true;} }
 protected override CreateParams CreateParams { get { var cp=base.CreateParams; cp.ExStyle|=WS_EX_TOOLWINDOW|WS_EX_NOACTIVATE|WS_EX_TRANSPARENT; return cp;} }
 protected override void WndProc(ref Message m){ if(m.Msg==0x84){m.Result=new IntPtr(-1);return;} base.WndProc(ref m); }
 void Status(string status){try{File.WriteAllText(logPath,DateTime.Now.ToString("s")+" "+status+"\r\n"+Attribution,Encoding.UTF8);}catch{}}
 void LoadCities() {

   try{
    foreach(string ln in File.ReadLines(Path.Combine(home,"cities15000.txt"),Encoding.UTF8)){
     string[] x=ln.Split('\t'); if(x.Length<15)continue; double a,b;
     if(!double.TryParse(x[4],NumberStyles.Float,inv,out a)||!double.TryParse(x[5],NumberStyles.Float,inv,out b))continue;

     string n=x[1];
     if(x[8]=="RU" || x[8]=="BY" || x[8]=="KZ" || x[8]=="UA"){
      foreach(string alt in x[3].Split(',')){
       bool cyr=false,latin=false; foreach(char c in alt){if(c>='\u0400'&&c<='\u04ff') cyr=true; if((c>='A'&&c<='Z')||(c>='a'&&c<='z'))latin=true;}
       if(cyr&&!latin && alt.Length<=60){n=alt;break;}
      }
     }
     if(x[1]=="Tyumen")n="Тюмень"; else if(x[1]=="Novyy Urengoy"||x[1]=="Novy Urengoy")n="Новый Уренгой"; else if(x[1]=="Nizhnevartovsk")n="Нижневартовск";
     cities.Add(new City(n,a,b));
    }
   }catch{}
 }
 static double Distance(City c,double lat,double lon){double r=Math.PI/180, a=(c.Lat-lat)*r, b=(c.Lon-lon)*r; double t=Math.Sin(a/2)*Math.Sin(a/2)+Math.Cos(lat*r)*Math.Cos(c.Lat*r)*Math.Sin(b/2)*Math.Sin(b/2);return 6371*2*Math.Asin(Math.Sqrt(Math.Min(1,t)));}
 void StartGeo(){
   try {
    watcher=new GeoCoordinateWatcher(GeoPositionAccuracy.Default); watcher.MovementThreshold=4000;
    watcher.PositionChanged+=delegate(object o,GeoPositionChangedEventArgs<GeoCoordinate> e) {
     var pos=e.Position.Location;if(pos.IsUnknown||pos.HorizontalAccuracy>50000)return;
     City nearest=null;double best=Double.MaxValue;
     foreach(City c in cities){double d=Distance(c,pos.Latitude,pos.Longitude);if(d<best){nearest=c;best=d;}}
     if(nearest==null||best>70)return;
     if(IsHandleCreated&&!IsDisposed)BeginInvoke((Action)delegate{ try{File.WriteAllText(Path.Combine(home,"location-status.txt"),"Windows location resolved: "+nearest.Name,Encoding.UTF8);File.WriteAllText(Path.Combine(home,"last-city.tsv"),nearest.Name+"\t"+nearest.Lat.ToString(inv)+"\t"+nearest.Lon.ToString(inv),Encoding.UTF8);}catch{} if(nearest.Name!=city.Name){city=nearest;temp=null;weatherAt=DateTime.MinValue;try{File.WriteAllText(Path.Combine(home,"last-city.tsv"),city.Name+"\t"+city.Lat.ToString(inv)+"\t"+city.Lon.ToString(inv),Encoding.UTF8);}catch{}Invalidate();RefreshWeather();} });
    };
    watcher.StatusChanged+=delegate(object o,GeoPositionStatusChangedEventArgs e){try{File.WriteAllText(Path.Combine(home,"location-status.txt"),"Windows location: "+e.Status.ToString(),Encoding.UTF8);}catch{}if(e.Status==GeoPositionStatus.Disabled)Status("Windows location unavailable; retaining last city.");};
    Task.Factory.StartNew(delegate{try{watcher.Start(false);}catch{Status("Windows location unavailable; retaining last city.");}});
   }catch{Status("Location provider unavailable.");}
 }
 async void RefreshWeather(){
   if(busy || double.IsNaN(city.Lat) || double.IsNaN(city.Lon))return; busy=true; City requested=city;
   try{
    var data=await Task.Factory.StartNew(delegate{
     ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
     string url="https://api.open-meteo.com/v1/forecast?latitude="+requested.Lat.ToString("F4",inv)+"&longitude="+requested.Lon.ToString("F4",inv)+"&current=temperature_2m,weather_code,is_day&timezone=auto";
     using(var wc=new WeatherClient()){wc.Headers.Add("User-Agent","YanWeather/1.0");string json=wc.DownloadString(url);var root=new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string,object>;return (Dictionary<string,object>)root["current"];}
    });
    if(city.Name==requested.Name){temp=Convert.ToDouble(data["temperature_2m"],inv);code=Convert.ToInt32(data["weather_code"],inv);day=Convert.ToInt32(data["is_day"],inv)==1;weatherAt=DateTime.Now;Status(city.Name+" "+temp.Value.ToString("F1",inv)+" C; icon="+IconFor(code,day)+"; city center only; weather OK.");}
   } catch(Exception ex){Status("Weather unavailable: "+ex.GetType().Name);}
   finally {busy=false;Invalidate();if(city.Name!=requested.Name)RefreshWeather();}
 }
 void LayoutWeather(){
   IntPtr task=FindWindow("Shell_TrayWnd",null); RECT r;
   if(task==IntPtr.Zero||!IsWindowVisible(task)||!GetWindowRect(task,out r)||r.B-r.T<24||r.R-r.L<600){if(Visible)Hide();return;}
   var screen=Screen.FromRectangle(Rectangle.FromLTRB(r.L,r.T,r.R,r.B));if(r.T>=screen.Bounds.Bottom-4){if(Visible)Hide();return;}
   bool old=dark;try{using(RegistryKey k=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))dark=k!=null && Convert.ToInt32(k.GetValue("SystemUsesLightTheme",1))==0;}catch{}
   int height=r.B-r.T; int width=Math.Min(240,(r.R-r.L)/5);
   Size desired=new Size(width,height-4); Point p=new Point(r.L+8,r.T+2);
   if(Bounds!=new Rectangle(p,desired))Bounds=new Rectangle(p,desired); if(!Visible)Show(); SetWindowPos(Handle,new IntPtr(-1),0,0,0,0,0x0013|0x0040);if(old!=dark)Invalidate();
 }
 enum WeatherSymbol { Unknown, Sun, Moon, PartlyDay, PartlyNight, Cloud, Fog, Drizzle, FreezingDrizzle, Rain, FreezingRain, Snow, SnowGrains, RainShowers, SnowShowers, Thunderstorm, Hail }
 static WeatherSymbol IconFor(int code,bool day){
   switch(code){
    case 0:return day?WeatherSymbol.Sun:WeatherSymbol.Moon;
    case 1:case 2:return day?WeatherSymbol.PartlyDay:WeatherSymbol.PartlyNight;
    case 3:return WeatherSymbol.Cloud;
    case 45:case 48:return WeatherSymbol.Fog;
    case 51:case 53:case 55:return WeatherSymbol.Drizzle;
    case 56:case 57:return WeatherSymbol.FreezingDrizzle;
    case 61:case 63:case 65:return WeatherSymbol.Rain;
    case 66:case 67:return WeatherSymbol.FreezingRain;
    case 71:case 73:case 75:return WeatherSymbol.Snow;
    case 77:return WeatherSymbol.SnowGrains;
    case 80:case 81:case 82:return WeatherSymbol.RainShowers;
    case 85:case 86:return WeatherSymbol.SnowShowers;
    case 95:case 97:return WeatherSymbol.Thunderstorm;
    case 96:case 99:return WeatherSymbol.Hail;
    default:return WeatherSymbol.Unknown;
   }
 }
 static void Cloud(Graphics g,Pen p,float x,float y,float scale){
   var st=g.Save();g.TranslateTransform(x,y);g.ScaleTransform(scale,scale);
   using(var gp=new GraphicsPath()){
    gp.AddBezier(5,5,1,5,0,0,5,-1);gp.AddBezier(5,-1,6,-7,13,-8,16,-2);gp.AddBezier(16,-2,23,-3,24,5,18,5);gp.AddLine(18,5,5,5);gp.CloseFigure();g.DrawPath(p,gp);
   }g.Restore(st);
 }
 static void Sun(Graphics g,Pen p,float x,float y,float scale){
   var st=g.Save();g.TranslateTransform(x,y);g.ScaleTransform(scale,scale);
   g.DrawEllipse(p,-5,-5,10,10);
   for(int i=0;i<8;i++){double a=i*Math.PI/4;g.DrawLine(p,(float)Math.Cos(a)*7,(float)Math.Sin(a)*7,(float)Math.Cos(a)*9,(float)Math.Sin(a)*9);}
   g.Restore(st);
 }
 static void Moon(Graphics g,Pen p,float x,float y,float scale){
   var st=g.Save();g.TranslateTransform(x,y);g.ScaleTransform(scale,scale);
   using(var gp=new GraphicsPath()){gp.AddBezier(0,-8,-8,-7,-9,4,-1,8);gp.AddBezier(-1,8,3,10,8,6,8,1);gp.AddBezier(8,1,0,5,-4,-1,0,-8);gp.CloseFigure();g.DrawPath(p,gp);}
   g.Restore(st);
 }
 static void Flake(Graphics g,Pen p,float x,float y,float r){
   g.DrawLine(p,x-r,y,x+r,y);g.DrawLine(p,x,y-r,x,y+r);
   g.DrawLine(p,x-r*.7f,y-r*.7f,x+r*.7f,y+r*.7f);g.DrawLine(p,x-r*.7f,y+r*.7f,x+r*.7f,y-r*.7f);
 }
 static void DrawWeatherIcon(Graphics g,WeatherSymbol symbol,Color fg){
   using(var pen=new Pen(fg,1.25f)){
    pen.StartCap=LineCap.Round;pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;
    if(symbol==WeatherSymbol.Unknown){g.DrawLine(pen,8,0,14,0);return;}
    if(symbol==WeatherSymbol.Sun){Sun(g,pen,11,0,1);return;}
    if(symbol==WeatherSymbol.Moon){Moon(g,pen,11,0,1);return;}
    if(symbol==WeatherSymbol.PartlyDay||symbol==WeatherSymbol.PartlyNight){
     if(symbol==WeatherSymbol.PartlyDay)Sun(g,pen,6,-5,.66f);else Moon(g,pen,6,-5,.62f);
     Cloud(g,pen,5,3,.80f);return;
    }
    if(symbol==WeatherSymbol.Cloud){Cloud(g,pen,0,0,1);return;}
    if(symbol==WeatherSymbol.Fog){Cloud(g,pen,2,-4,.85f);g.DrawLine(pen,2,4,20,4);g.DrawLine(pen,5,8,23,8);return;}
    Cloud(g,pen,2,-5,.84f);
    if(symbol==WeatherSymbol.Snow||symbol==WeatherSymbol.SnowShowers||symbol==WeatherSymbol.SnowGrains){
      Flake(g,pen,7,6,symbol==WeatherSymbol.SnowGrains?1.4f:2.2f);Flake(g,pen,16,8,symbol==WeatherSymbol.SnowGrains?1.4f:2.2f);if(symbol==WeatherSymbol.SnowShowers)Flake(g,pen,21,4,1.5f);return;
    }
    if(symbol==WeatherSymbol.Thunderstorm||symbol==WeatherSymbol.Hail){
      g.DrawLines(pen,new[]{new PointF(12,1),new PointF(9,6),new PointF(14,6),new PointF(11,11)});
      if(symbol==WeatherSymbol.Hail){g.DrawEllipse(pen,4,8,2,2);g.DrawEllipse(pen,19,7,2,2);}return;
    }
    if(symbol==WeatherSymbol.FreezingDrizzle||symbol==WeatherSymbol.FreezingRain){
      Flake(g,pen,17,7,2f);g.DrawLine(pen,8,4,6,9);return;
    }
    if(symbol==WeatherSymbol.Drizzle){g.DrawLine(pen,7,5,6,6);g.DrawLine(pen,14,7,13,8);g.DrawLine(pen,20,4,19,5);return;}
    if(symbol==WeatherSymbol.Rain||symbol==WeatherSymbol.RainShowers){
      if(symbol==WeatherSymbol.RainShowers){g.DrawLine(pen,6,3,6,9);g.DrawLine(pen,12,3,12,9);g.DrawLine(pen,18,3,18,9);}else{g.DrawLine(pen,9,3,9,9);g.DrawLine(pen,15,3,15,9);}
    }
   }
 }
 static bool TestIcons(){
   int[][] groups={new[]{0},new[]{1,2},new[]{3},new[]{45,48},new[]{51,53,55},new[]{56,57},new[]{61,63,65},new[]{66,67},new[]{71,73,75},new[]{77},new[]{80,81,82},new[]{85,86},new[]{95,97},new[]{96,99}};
   WeatherSymbol[] expected={WeatherSymbol.Sun,WeatherSymbol.PartlyDay,WeatherSymbol.Cloud,WeatherSymbol.Fog,WeatherSymbol.Drizzle,WeatherSymbol.FreezingDrizzle,WeatherSymbol.Rain,WeatherSymbol.FreezingRain,WeatherSymbol.Snow,WeatherSymbol.SnowGrains,WeatherSymbol.RainShowers,WeatherSymbol.SnowShowers,WeatherSymbol.Thunderstorm,WeatherSymbol.Hail};
   for(int i=0;i<groups.Length;i++)foreach(int c in groups[i])if(IconFor(c,true)!=expected[i])return false;
   return IconFor(0,false)==WeatherSymbol.Moon&&IconFor(1,false)==WeatherSymbol.PartlyNight&&IconFor(2,false)==WeatherSymbol.PartlyNight&&IconFor(-1,true)==WeatherSymbol.Unknown;
 }
 protected override void OnPaint(PaintEventArgs e){
   base.OnPaint(e);
   Graphics g=e.Graphics;
   // TransparencyKey leaves the entire unused rectangle transparent. Use
   // monochrome grid-fitted glyphs to avoid a magenta antialias fringe.
   g.Clear(Color.Magenta); g.SmoothingMode=SmoothingMode.None;
   g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.SingleBitPerPixelGridFit;
   Color fg=dark?Color.FromArgb(246,246,246):Color.FromArgb(31,31,31);
   float scale=Math.Max(.85f,Math.Min(2f,Height/44f));
   bool fresh=temp.HasValue&&(DateTime.Now-weatherAt).TotalMinutes<35;
   string value=fresh?Math.Round(temp.Value).ToString("0",inv).Replace("-","−")+"°C":"—°C";
   var saved=g.Save();g.TranslateTransform(1,Height/2f);g.ScaleTransform(scale,scale);
   DrawWeatherIcon(g, fresh ? IconFor(code,day) : WeatherSymbol.Unknown,fg);
   g.Restore(saved);
   using(var f=new Font("Segoe UI",13f*scale,FontStyle.Regular,GraphicsUnit.Pixel))
   using(var brush=new SolidBrush(fg))
   using(var fmt=new StringFormat(StringFormat.GenericTypographic)){
    fmt.Alignment=StringAlignment.Near;fmt.LineAlignment=StringAlignment.Center;fmt.Trimming=StringTrimming.EllipsisCharacter;fmt.FormatFlags|=StringFormatFlags.NoWrap;
    g.DrawString(city.Name+"  "+value,f,brush,new RectangleF(27*scale,0,Math.Max(10,Width-28*scale),Height),fmt);
   }
 }
 [STAThread] static void Main(string[] args){if(args.Length==1 && args[0]=="--self-test"){Environment.ExitCode=TestIcons()?0:1;return;}bool first;using(var mutex=new Mutex(true,"Local\\YanWeatherWidget",out first)){if(!first)return;SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Application.Run(new WeatherForm());}}
}
