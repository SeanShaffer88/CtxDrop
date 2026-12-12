using System.Reflection;
using System.Runtime.InteropServices;
using CtxDrop.Core;

internal static class Program
{
    [DllImport("user32.dll", EntryPoint="SendMessageW")]
    static extern nint SendMessage(nint window,uint message,nint wParam,nint lParam);

    [STAThread]
    static int Main()
    {
        string marker=Path.Combine(AppContext.BaseDirectory,"CtxDrop.portable"), config=Path.Combine(AppContext.BaseDirectory,"config.json");
        string pdfFixture=Path.Combine(AppContext.BaseDirectory,"menu-fixture-"+Guid.NewGuid().ToString("N")+".pdf");
        string pngFixture=Path.ChangeExtension(pdfFixture,".png");
        if(File.Exists(marker)||File.Exists(config)) throw new InvalidOperationException("This probe requires a clean private output directory.");
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        File.WriteAllText(marker,"");
        try
        {
            var initial=new Settings{Theme="system",DropTarget=new(){Width=92,Height=92,Locked=false,SnapToEdges=false,AlwaysOnTop=false}};
            if(!SettingsStore.TrySave(initial))throw new Exception("Cannot save isolated fixture settings.");
            var type=typeof(Settings).Assembly.GetType("CtxDrop.UI.DropTargetForm",throwOnError:true)!;
            // The host is unused for these messages: no startup hooks, watches, tray or Send To synchronization are created.
            using var target=(Form)Activator.CreateInstance(type,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,[null],null)!;
            _=target.Handle;
            var area=Screen.FromRectangle(target.Bounds).WorkingArea;
            target.Location=new Point(area.Left+80,area.Top+80);
            var start=target.Bounds;
            Wheel(target,60,true);Equal(start.Size,target.Size,"partial wheel");
            Wheel(target,60,true);Saved(100,100,"high-resolution accumulation");
            var enlarged=target.Bounds;
            Equal(new Point(start.Left+start.Width/2,start.Top+start.Height/2),new Point(enlarged.Left+enlarged.Width/2,enlarged.Top+enlarged.Height/2),"centered growth");
            Wheel(target,120,false);Equal(enlarged,target.Bounds,"plain wheel");
            Wheel(target,120,true,new Point(area.Right+50,area.Bottom+50));Equal(enlarged,target.Bounds,"outside wheel");
            Invoke(type,target,"SetLocked",true);Wheel(target,120,true);Equal(enlarged,target.Bounds,"locked wheel");Invoke(type,target,"SetLocked",false);
            Wheel(target,-120,true);Saved(92,92,"negative wheel");
            foreach(string style in new[]{"edge","minimal"})
            {
                Invoke(type,target,"ApplyBoxStyle",style);var before=target.Bounds;Wheel(target,120,true);Equal(before,target.Bounds,style+" wheel");
            }
            Invoke(type,target,"ApplyBoxStyle","tile");
            target.Location=new Point(area.Right-target.Width/2,area.Bottom-target.Height/2);
            Wheel(target,120,true);
            if(!area.Contains(target.Bounds))throw new Exception("Resize escaped working area.");
            var saved=SettingsStore.Load().Settings.DropTarget;
            if(saved.X!=target.Left||saved.Y!=target.Top)throw new Exception("Saved position differs from clamped window.");
            using var restored=(Form)Activator.CreateInstance(type,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,[null],null)!;
            _=restored.Handle;
            Equal(target.Size,restored.Size,"saved size restoration");
            Console.WriteLine($"Native WM_MOUSEWHEEL PASS: high-resolution, negative, plain/outside no-op, locked/Edge/Minimal no-op, working-area clamp, persistence/restoration; DPI={target.DeviceDpi}.");
            using(var document=new PdfSharp.Pdf.PdfDocument()){document.AddPage();document.Save(pdfFixture);}
            VerifyMenuGeometry(pdfFixture,"Extract");
            using(var bitmap=new Bitmap(32,24)){bitmap.Save(pngFixture,System.Drawing.Imaging.ImageFormat.Png);}
            VerifyMenuGeometry(pngFixture,"Convert");
            Console.WriteLine("Physical held-Ctrl delivery, inactive-hover routing and other monitor/DPI contexts require separate qualification.");
            return 0;
        }
        finally
        {
            foreach(var file in new[]{config,config+".tmp",marker,pdfFixture,pngFixture})if(File.Exists(file))File.Delete(file);
        }
    }
    static void VerifyMenuGeometry(string fixture,string expectedFirst)
    {
        var type=typeof(Settings).Assembly.GetType("CtxDrop.UI.MenuForm",true)!;
        using var form=(Form)Activator.CreateInstance(type,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,[null,new[]{fixture},null,null,null,false,null],null)!;
        _=form.Handle;
        type.GetMethod("OnShown",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(form,[EventArgs.Empty]);
        var phase=type.GetField("_phase",BindingFlags.Instance|BindingFlags.NonPublic)!;
        var clock=System.Diagnostics.Stopwatch.StartNew();
        while(phase.GetValue(form)?.ToString()!="Menu" && clock.Elapsed<TimeSpan.FromSeconds(20))
        {Application.DoEvents();Thread.Sleep(5);}
        if(phase.GetValue(form)?.ToString()!="Menu")throw new Exception("Menu did not finish bounded inspection.");
        form.PerformLayout();
        var menu=(MenuStrip)type.GetField("_treeMenu",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(form)!;
        var header=(Control)type.GetField("_header",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(form)!;
        var footer=(Control)type.GetField("_footer",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(form)!;
        if(menu.Top<header.Bottom||menu.Bottom>footer.Top)throw new Exception("Menu root is overlapped by header/footer docking.");
        var first=menu.Items.OfType<ToolStripMenuItem>().First();
        if(first.AccessibleName!=expectedFirst||first.Bounds.Top<0)throw new Exception("First contextual category is not visible at the menu top.");
        foreach(var item in menu.Items.OfType<ToolStripMenuItem>())
            if(TextRenderer.MeasureText(item.AccessibleName,item.Font).Width>item.Width-80)throw new Exception("A root label has insufficient allocated text width.");
        var file=menu.Items.OfType<ToolStripMenuItem>().Last();
        Console.WriteLine($"Native menu geometry: {Path.GetExtension(fixture)}, display={menu.DisplayRectangle}, File={file.Bounds}, overflow={file.Overflow}, placement={file.Placement}, overflowButtonVisible={menu.OverflowButton.Visible}");
        if(file.AccessibleName!="File"||file.Bounds.Bottom>menu.DisplayRectangle.Bottom)throw new Exception("Universal File category is clipped.");
        if(menu.OverflowButton.Visible||menu.Items[^1]!=file||menu.Items[menu.Items.Count-2] is not ToolStripSeparator)throw new Exception("Universal File must remain last after a visible divider.");
        var hint=(Control)type.GetField("_hint",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(form)!;if(hint.Parent is not null)throw new Exception("Keyboard hint remains in footer accessibility tree.");
        var fileBar=(Control)type.GetField("_fileBar",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(form)!;if(fileBar.Controls.Count!=5||fileBar.Controls.Cast<Control>().Any(button=>string.IsNullOrWhiteSpace(button.AccessibleName)||button.Text.Length!=0))throw new Exception("Icon toolbar contract failed.");
        Console.WriteLine($"Native hidden menu layout PASS: header={header.Bounds}, tree={menu.Bounds}, footer={footer.Bounds}; first category {expectedFirst}, File remains visible.");
    }
    static void Invoke(Type type,object target,string method,object value)=>type.GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(target,[value]);
    static void Wheel(Form target,int delta,bool control,Point? location=null)
    {
        var p=location??new Point(target.Left+target.Width/2,target.Top+target.Height/2);
        uint flags=((uint)(ushort)delta<<16)|(control?8u:0u);
        uint coordinates=(uint)(ushort)p.X|((uint)(ushort)p.Y<<16);
        SendMessage(target.Handle,0x020A,unchecked((nint)(int)flags),unchecked((nint)(int)coordinates));
    }
    static void Saved(int width,int height,string label)
    {
        var saved=SettingsStore.Load().Settings.DropTarget;
        if(saved.Width!=width||saved.Height!=height)throw new Exception(label+" did not persist logical size.");
    }
    static void Equal<T>(T expected,T actual,string label)where T:notnull
    {if(!EqualityComparer<T>.Default.Equals(expected,actual))throw new Exception(label+" changed unexpectedly.");}
}
