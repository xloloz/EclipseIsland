using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

// A real embedded web dashboard. Cloudflare Access still authenticates every
// privileged request; the verified device entitlement only exposes this view.
internal sealed class OwnerEmbeddedPanel : Grid
{
    private readonly Func<bool> allowed;
    private readonly Grid webHost = new();
    private readonly TextBlock status;
    private readonly Button retry;
    private WebView2? view;
    private long generation;
    private bool active, loading;

    private static readonly Brush Surface = new SolidColorBrush(Color.FromRgb(32,35,46));
    private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(111,92,201));

    internal OwnerEmbeddedPanel(Func<bool> allowed)
    {
        this.allowed = allowed;
        Margin = new Thickness(10,4,10,6);
        RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        var header = new StackPanel{Margin=new Thickness(0,0,0,8)};
        var bar = new DockPanel{LastChildFill=true};
        var buttons = new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        retry=MakeButton("Reload",false);
        var fallback=MakeButton("Open in browser",false);
        retry.Click+=(_,_)=>{if(allowed()){Stop();Activate();}};
        fallback.Click+=(_,_)=>{
            if(!allowed())return;
            try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(OwnerNavigation.CenterUrl){UseShellExecute=true});}
            catch{status.Text="Could not open the system browser.";}
        };
        buttons.Children.Add(retry);
        buttons.Children.Add(fallback);
        DockPanel.SetDock(buttons,Dock.Right);
        bar.Children.Add(buttons);
        bar.Children.Add(new TextBlock{Text="Owner Center",FontSize=22,FontWeight=FontWeights.SemiBold,Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center});
        header.Children.Add(bar);
        status=new TextBlock{Text="Owner license verified online",Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap,FontSize=12,Margin=new Thickness(0,6,0,0)};
        header.Children.Add(status);
        Children.Add(header);
        webHost.Background=Surface;
        Grid.SetRow(webHost,1);
        Children.Add(webHost);
        // Never create a web runtime in the constructor.
    }

    private static Button MakeButton(string label,bool primary)=>new(){Content=label,Background=primary?Accent:Surface,Foreground=Brushes.White,BorderBrush=new SolidColorBrush(Color.FromRgb(63,65,80)),Padding=new Thickness(10,6,10,6),Margin=new Thickness(7,0,0,0),MinHeight=32,Cursor=System.Windows.Input.Cursors.Hand};

    // Only the dashboard and explicit Cloudflare authentication origins may
    // navigate this private view. Do not bridge JavaScript or import cookies.
    internal static bool TrustedNavigation(string? url)
    {
        if(!Uri.TryCreate(url,UriKind.Absolute,out var u)||u.Scheme!=Uri.UriSchemeHttps||!u.IsDefaultPort||!string.IsNullOrEmpty(u.UserInfo))return false;
        return u.IdnHost.ToLowerInvariant() is "eclipse-owner.monzterrocks.workers.dev"
            or "purple-bar-ea2d.cloudflareaccess.com" or "dash.cloudflare.com"
            or "login.cloudflare.com" or "accounts.cloudflare.com" or "sso.cloudflare.com";
    }

    internal bool HasBrowser=>view!=null;
    internal void Activate()
    {
        if(!allowed()){Stop();status.Text="Owner verification required.";return;}
        if(active&&(loading||view!=null))return;
        active=true;
        _=LoadAsync();
    }

    private async Task LoadAsync()
    {
        if(loading||!active||!allowed())return;
        loading=true;
        var ticket=++generation;
        WebView2? candidate=null;
        status.Text="Opening your protected dashboard…";
        retry.IsEnabled=false;
        try
        {
            var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EclipseIsland","OwnerWebView");
            // App-private WebView2 profile; the runtime manages its own session
            // cookies. Eclipse never reads credentials, cookies or page content.
            var env=await CoreWebView2Environment.CreateAsync(userDataFolder:folder);
            if(!Current(ticket))return;
            candidate=new WebView2{HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch};
            view=candidate;
            webHost.Children.Add(candidate);
            await candidate.EnsureCoreWebView2Async(env);
            if(!Current(ticket)||!ReferenceEquals(view,candidate))return;
            var core=candidate.CoreWebView2;
            core.Settings.AreHostObjectsAllowed=false;
            core.Settings.IsWebMessageEnabled=false;
            core.Settings.AreDevToolsEnabled=false;
            core.Settings.AreDefaultScriptDialogsEnabled=true;
            core.Settings.AreDefaultContextMenusEnabled=true;
            core.Settings.IsStatusBarEnabled=false;
            core.NavigationStarting+=(_,e)=>{
                if(!Current(ticket)||!TrustedNavigation(e.Uri)){
                    e.Cancel=true;
                    if(Current(ticket))status.Text="This sign-in or link needs your external browser. Use Open in browser if necessary.";
                }
                else status.Text="Loading protected Owner Center…";
            };
            core.NavigationCompleted+=(_,e)=>{
                if(Current(ticket))status.Text=e.IsSuccess
                    ?"Protected by Cloudflare Access · sign in if requested"
                    :"Dashboard could not load. Reload or use Open in browser.";
            };
            core.NewWindowRequested+=(_,e)=>{
                e.Handled=true;
                if(!Current(ticket))return;
                if(TrustedNavigation(e.Uri))core.Navigate(e.Uri);
                else status.Text="This link or sign-in opens externally. Use Open in browser if needed.";
            };
            core.PermissionRequested+=(_,e)=>{e.State=CoreWebView2PermissionState.Deny;};
            core.DownloadStarting+=(_,e)=>{e.Cancel=true;};
            core.ProcessFailed+=(_,_)=>{
                Dispatcher.BeginInvoke(new Action(()=>{
                    if(!Current(ticket))return;
                    Stop();
                    status.Text="Owner dashboard stopped. Click Reload to retry.";
                }));
            };
            core.Navigate(OwnerNavigation.CenterUrl);
        }
        catch(WebView2RuntimeNotFoundException)
        {
            if(Current(ticket))status.Text="Microsoft Edge WebView2 Runtime is not installed. Use Open in browser or install the official runtime.";
            ReleaseCandidate(candidate);
        }
        catch(Exception)
        {
            if(Current(ticket))status.Text="Could not initialize the embedded dashboard. Reload or use Open in browser.";
            ReleaseCandidate(candidate);
        }
        finally
        {
            if(ticket==generation){loading=false;retry.IsEnabled=true;}
            else ReleaseCandidate(candidate);
        }
    }

    private bool Current(long ticket)=>active&&allowed()&&ticket==generation;

    private void ReleaseCandidate(WebView2? candidate)
    {
        if(candidate==null||!ReferenceEquals(view,candidate))return;
        view=null;
        webHost.Children.Remove(candidate);
        try{candidate.Dispose();}catch{}
    }

    internal void Stop()
    {
        active=false;
        generation++;
        loading=false;
        ReleaseCandidate(view);
        retry.IsEnabled=true;
    }

    internal static string SelfTest()
    {
        if(!TrustedNavigation(OwnerNavigation.CenterUrl)||
           !TrustedNavigation("https://purple-bar-ea2d.cloudflareaccess.com/cdn-cgi/access/login")||
           !TrustedNavigation("https://dash.cloudflare.com/login")||
           TrustedNavigation("http://eclipse-owner.monzterrocks.workers.dev/")||
           TrustedNavigation("https://eclipse-owner.monzterrocks.workers.dev.attacker.invalid/")||
           TrustedNavigation("https://attacker.invalid@eclipse-owner.monzterrocks.workers.dev/")||
           TrustedNavigation("https://eclipse-owner.monzterrocks.workers.dev:444/")||
           TrustedNavigation("file:///C:/Windows/test")||
           TrustedNavigation("javascript:alert(1)"))
            throw new InvalidOperationException("Embedded owner origin policy regression");
        var panel=new OwnerEmbeddedPanel(()=>false);
        panel.Activate();
        if(panel.HasBrowser)throw new InvalidOperationException("Unauthorized WebView creation");
        panel.Stop();

        // Probe the official runtime loader in the isolated single-file EXE.
        // Missing runtime is a supported fallback; a missing native DLL is not.
        string runtime;
        try{runtime=CoreWebView2Environment.GetAvailableBrowserVersionString();}
        catch(WebView2RuntimeNotFoundException){runtime="Not installed (external browser fallback)";}
        return "PASS: owner view lazy creation, non-owner denial, strict HTTPS origins and WebView2 loader. Runtime: "+runtime;
    }
}
