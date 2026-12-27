using System;
using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

// The owner license controls visibility, Cloudflare controls authorization.
// Google authentication is never performed inside this browser.
internal sealed class OwnerEmbeddedPanel : Grid
{
    private readonly Func<bool> allowed;
    private readonly Grid webHost=new();
    private readonly StackPanel empty;
    private readonly TextBlock status,description;
    private readonly Button signIn,retry,signOut,cancel,fitPage;
    private readonly DispatcherTimer fitTimer;
    private bool fitEnabled=true,fitMeasuring,fitReady;
    private double measuredWidth,measuredHeight;
    private DateTimeOffset resizeAt;
    private readonly OwnerOAuthSession session=new();
    private WebView2? view;
    private CancellationTokenSource? lifetime,operation;
    private long generation;
    private bool active,busy,attemptedRestore;
    private static readonly Brush Surface=new SolidColorBrush(Color.FromRgb(32,35,46));
    private static readonly Brush Accent=new SolidColorBrush(Color.FromRgb(111,92,201));

    internal OwnerEmbeddedPanel(Func<bool> allowed)
    {
        this.allowed=allowed;
        Margin=new Thickness(10,4,10,6);
        RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        var header=new StackPanel{Margin=new Thickness(0,0,0,8)};
        var bar=new DockPanel{LastChildFill=true};
        var buttons=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        retry=MakeButton("Reload",false);signOut=MakeButton("Sign out",false);
        cancel=MakeButton("Cancel",false);
        fitPage=MakeButton("Fit: On",false);fitPage.MinWidth=90;
        fitPage.ToolTip="Automatically fit the entire dashboard. Click to use actual size.";
        fitPage.Click+=(_,_)=>ToggleFit();
        var fallback=MakeButton("Open in browser",false);
        retry.Click+=async (_,_)=>await RunAsync(false);
        signOut.Click+=async (_,_)=>await SignOutAsync();
        cancel.Click+=(_,_)=>operation?.Cancel();
        fallback.Click+=(_,_)=>{
            if(!allowed()||!active)return;
            try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(OwnerNavigation.CenterUrl){UseShellExecute=true});}
            catch{status.Text="Could not open the system browser.";}
        };
        buttons.Children.Add(fitPage);buttons.Children.Add(retry);buttons.Children.Add(signOut);buttons.Children.Add(cancel);buttons.Children.Add(fallback);
        DockPanel.SetDock(buttons,Dock.Right);
        bar.Children.Add(buttons);
        bar.Children.Add(new TextBlock{Text="Owner Center",FontSize=22,FontWeight=FontWeights.SemiBold,Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center});
        header.Children.Add(bar);
        status=new TextBlock{Text="Cloudflare Access · owner verification required",Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap,FontSize=12,Margin=new Thickness(0,6,0,0)};
        header.Children.Add(status);
        Children.Add(header);
        webHost.Background=Surface;
        Grid.SetRow(webHost,1);Children.Add(webHost);
        empty=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,MaxWidth=420,Margin=new Thickness(24)};
        empty.Children.Add(new TextBlock{Text="Sign in to Owner Center",Foreground=Brushes.White,FontSize=24,FontWeight=FontWeights.SemiBold,TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap});
        description=new TextBlock{Text="Authenticate in your default browser, then return here. Eclipse securely remembers your Cloudflare session on this Windows account.",Foreground=Brushes.Silver,FontSize=14,TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center,Margin=new Thickness(0,12,0,16)};
        empty.Children.Add(description);
        signIn=MakeButton("Sign in securely",true);signIn.HorizontalAlignment=HorizontalAlignment.Center;
        signIn.Click+=async (_,_)=>await RunAsync(true);
        empty.Children.Add(signIn);webHost.Children.Add(empty);
        fitTimer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(650)};
        fitTimer.Tick+=async (_,_)=>await FitOnceAsync();
        webHost.SizeChanged+=(_,_)=>resizeAt=DateTimeOffset.UtcNow;
        IsVisibleChanged+=(_,_)=>UpdateFitTimer();
        UpdateButtons();
    }

    private static Button MakeButton(string label,bool primary)=>new(){Content=label,Background=primary?Accent:Surface,Foreground=Brushes.White,BorderBrush=new SolidColorBrush(Color.FromRgb(63,65,80)),Padding=new Thickness(10,6,10,6),Margin=new Thickness(7,0,0,0),MinHeight=32,Cursor=System.Windows.Input.Cursors.Hand};
    internal bool HasBrowser=>view!=null;
    internal static bool TrustedNavigation(string? url)=>OwnerOAuthSession.IsDashboardRequest(url);
    private bool Current(long ticket)=>active&&allowed()&&ticket==generation&&lifetime!=null&&!lifetime.IsCancellationRequested;

    private void UpdateButtons()
    {
        retry.IsEnabled=active&&allowed()&&!busy;
        signIn.IsEnabled=active&&allowed()&&!busy;
        signOut.IsEnabled=active&&allowed()&&!busy&&(session.HasSavedSession||view!=null);
        cancel.Visibility=busy?Visibility.Visible:Visibility.Collapsed;
        cancel.IsEnabled=busy;
        fitPage.IsEnabled=active&&allowed()&&fitReady&&view!=null;
    }

    internal void HideForTab()
    {
        Visibility=Visibility.Collapsed;
        fitTimer.Stop();
        if(!allowed())Stop();
    }

    internal void Activate()
    {
        if(!allowed()){Stop();return;}
        Visibility=Visibility.Visible;
        if(!active)
        {
            active=true;attemptedRestore=false;generation++;
            lifetime=new CancellationTokenSource();
        }
        UpdateButtons();UpdateFitTimer();
        if(!attemptedRestore)
        {
            attemptedRestore=true;
            _=RunAsync(false);
        }
    }

    private void ShowMessage(string message)
    {
        status.Text=message;description.Text=message;
        empty.Visibility=Visibility.Visible;
    }

    private void ReleaseView()
    {
        fitTimer.Stop();fitReady=false;measuredWidth=0;measuredHeight=0;
        var old=view;view=null;
        fitPage.Content=fitEnabled?"Fit: On":"Fit: Off";
        fitPage.IsEnabled=false;
        if(old!=null){webHost.Children.Remove(old);try{old.Dispose();}catch{}}
        empty.Visibility=Visibility.Visible;
    }

    private async Task RunAsync(bool interactive)
    {
        if(!active||!allowed()||busy||lifetime==null)return;
        var ticket=generation;
        var op=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        operation=op;busy=true;UpdateButtons();
        try
        {
            if(interactive||view==null)
                ShowMessage(interactive?"Preparing secure browser sign-in…":"Checking for your saved Cloudflare session…");
            // Explicit sign in is interactive; the default path restores only.
            // It never pops a browser open unexpectedly after a restart.
            string? token=interactive?await session.SignInAsync(()=>{
                if(Current(ticket))ShowMessage("Complete Google or Cloudflare sign-in in your browser. Eclipse will open the dashboard automatically.");
            },op.Token):await session.GetAccessTokenAsync(op.Token);
            if(!Current(ticket)||op.IsCancellationRequested)return;
            if(token==null)
            {
                ReleaseView();
                ShowMessage("Sign in once using your browser. Your Windows-encrypted session is saved for future launches.");
                return;
            }
            if(!await session.ProbeAsync(token,op.Token))
            {
                if(Current(ticket)){ReleaseView();ShowMessage("Cloudflare did not authorize the Owner Center. Check Managed OAuth and your Owner Only policy, then sign in again.");}
                return;
            }
            if(!Current(ticket)||op.IsCancellationRequested)return;
            if(view?.CoreWebView2 is CoreWebView2 existing)
            {
                existing.Navigate(OwnerNavigation.CenterUrl);
                return;
            }
            await CreateDashboardAsync(ticket,op.Token);
        }
        catch(OwnerOAuthException ex){if(Current(ticket)){ReleaseView();ShowMessage(ex.Message);}}
        catch(OperationCanceledException){if(Current(ticket)){ReleaseView();ShowMessage("Sign-in cancelled or timed out. Click Sign in securely to retry.");}}
        catch(WebView2RuntimeNotFoundException){if(Current(ticket)){ReleaseView();ShowMessage("The Microsoft Edge WebView2 Runtime is missing. Install it or use Open in browser.");}}
        catch(Exception){if(Current(ticket)){ReleaseView();ShowMessage("Could not open Owner Center. Check your network and Managed OAuth settings, then retry.");}}
        finally
        {
            if(ReferenceEquals(operation,op)){operation=null;busy=false;if(Current(ticket))UpdateButtons();}
            op.Dispose();
        }
    }

    private async Task CreateDashboardAsync(long ticket,CancellationToken ct)
    {
        status.Text="Opening authenticated Owner Center…";
        var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EclipseIsland","OwnerOAuthWebView");
        var env=await CoreWebView2Environment.CreateAsync(userDataFolder:folder);
        if(!Current(ticket)||ct.IsCancellationRequested)return;
        var options=env.CreateCoreWebView2ControllerOptions();
        options.IsInPrivateModeEnabled=true;
        var candidate=new WebView2{HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch,Visibility=Visibility.Hidden,ZoomFactor=1.0};
        view=candidate;webHost.Children.Add(candidate);
        await candidate.EnsureCoreWebView2Async(env,options);
        if(!Current(ticket)||ct.IsCancellationRequested||!ReferenceEquals(view,candidate))
        {
            if(ReferenceEquals(view,candidate))ReleaseView();
            return;
        }
        var core=candidate.CoreWebView2;
        if(!core.Profile.IsInPrivateModeEnabled)throw new InvalidOperationException("Owner OAuth profile must be private");
        core.Settings.AreHostObjectsAllowed=false;
        core.Settings.IsWebMessageEnabled=false;
        core.Settings.AreDevToolsEnabled=false;
        core.Settings.AreDefaultContextMenusEnabled=false;
        core.Settings.IsStatusBarEnabled=false;
        core.Profile.IsGeneralAutofillEnabled=false;
        core.Profile.IsPasswordAutosaveEnabled=false;
        core.NavigationStarting+=(_,e)=>{
            if(!Current(ticket)||!TrustedNavigation(e.Uri))
            {
                e.Cancel=true;
                if(Current(ticket))status.Text="Blocked an external or authentication redirect. Use Reload or Sign in securely.";
            }
            else {status.Text="Loading Owner Center…";fitReady=false;fitTimer.Stop();}
        };
        core.FrameNavigationStarting+=(_,e)=>{if(!Current(ticket)||!TrustedNavigation(e.Uri))e.Cancel=true;};
        core.NewWindowRequested+=(_,e)=>{
            e.Handled=true;
            if(Current(ticket)&&TrustedNavigation(e.Uri))core.Navigate(e.Uri);
        };
        core.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
        core.DownloadStarting+=(_,e)=>e.Cancel=true;
        // All network requests are gated, not just the top-level document. No
        // credentials are added to other origins. No page/JS sees the token.
        core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested+=async (_,e)=>{
            var deferral=e.GetDeferral();
            try
            {
                if(!Current(ticket)||!TrustedNavigation(e.Request.Uri))
                {
                    e.Response=Denied(env,403);
                    return;
                }
                var life=lifetime;
                if(life==null){e.Response=Denied(env,403);return;}
                string? token=await session.GetAccessTokenAsync(life.Token);
                if(!Current(ticket)||!ReferenceEquals(view,candidate)||token==null)
                {
                    e.Response=Denied(env,401);
                    if(Current(ticket))QueueSessionFailure(ticket,candidate,"Your Cloudflare session expired. Sign in securely to continue.");
                    return;
                }
                e.Request.Headers.SetHeader("Authorization","Bearer "+token);
            }
            catch
            {
                try{e.Response=Denied(env,401);}catch{}
                if(Current(ticket))QueueSessionFailure(ticket,candidate,"Cloudflare session could not be renewed. Reload or sign in again.");
            }
            finally{try{deferral.Complete();}catch{}}
        };
        core.NavigationCompleted+=(_,e)=>{
            if(!Current(ticket)||!ReferenceEquals(view,candidate))return;
            if(e.IsSuccess&&e.HttpStatusCode>=200&&e.HttpStatusCode<400&&TrustedNavigation(core.Source))
            {
                empty.Visibility=Visibility.Collapsed;candidate.Visibility=Visibility.Visible;
                fitReady=true;measuredWidth=0;measuredHeight=0;UpdateFitTimer();
                _=FitOnceAsync();
                status.Text=session.IsRemembered?"Owner Center · encrypted sign-in saved":"Owner Center · sign-in active; no refresh session saved";
                UpdateButtons();
            }
            else if(e.HttpStatusCode is 401 or 403)QueueSessionFailure(ticket,candidate,"Cloudflare denied access. Sign in securely again.");
            else if(e.WebErrorStatus!=CoreWebView2WebErrorStatus.OperationCanceled)
                QueueSessionFailure(ticket,candidate,"Could not load the dashboard. Try Reload or Open in browser.");
        };
        core.ProcessFailed+=(_,_)=>QueueSessionFailure(ticket,candidate,"Owner dashboard stopped. Click Reload to retry.");
        core.Navigate(OwnerNavigation.CenterUrl);
    }

    private void ToggleFit()
    {
        if(!active||!allowed()||!fitReady||view==null)return;
        fitEnabled=!fitEnabled;
        measuredWidth=0;measuredHeight=0;
        if(!fitEnabled)view.ZoomFactor=OwnerDashboardFit.MaxZoom;
        fitPage.Content=fitEnabled?"Fit: On":"Fit: Off";
        fitPage.ToolTip=fitEnabled?"Automatically fit the entire dashboard. Click to use actual size.":"Actual size. Click to fit the page.";
        UpdateFitTimer();
        if(fitEnabled)_=FitOnceAsync();
    }

    private void UpdateFitTimer()
    {
        if(fitEnabled&&fitReady&&active&&allowed()&&IsVisible&&view!=null)fitTimer.Start();
        else fitTimer.Stop();
    }

    // Measure only layout geometry from the trusted dashboard. Never read
    // license values, form fields, cookies or credentials. The existing
    // no-web-message/no-host-object authentication boundary is unchanged.
    private const string MeasureScript="""
(() => {
 const d=document.documentElement,b=document.body;
 if(!d||!b)return null;
 return [d.clientWidth,d.clientHeight,Math.max(d.scrollWidth,b.scrollWidth),Math.max(d.scrollHeight,b.scrollHeight)];
})()
""";

    private async Task FitOnceAsync()
    {
        if(fitMeasuring||!fitEnabled||!fitReady||!active||!allowed()||!IsVisible||
           Window.GetWindow(this)?.WindowState==WindowState.Minimized||
           view is not WebView2 candidate||candidate.CoreWebView2 is not CoreWebView2 core||
           !TrustedNavigation(core.Source))return;
        if(DateTimeOffset.UtcNow-resizeAt<TimeSpan.FromMilliseconds(200))return;
        var ticket=generation;
        fitMeasuring=true;
        try
        {
            double width=webHost.ActualWidth,height=webHost.ActualHeight;
            if(width<1||height<1)return;
            double current=candidate.ZoomFactor;
            if(measuredWidth>0&&measuredHeight>0&&
                (Math.Abs(width-measuredWidth)>6||Math.Abs(height-measuredHeight)>6))
            {
                double resized=OwnerDashboardFit.Resized(current,measuredWidth,measuredHeight,width,height);
                if(resized-current>.025)
                {
                    candidate.ZoomFactor=resized;current=resized;
                    await Task.Delay(100);
                }
            }
            measuredWidth=width;measuredHeight=height;
            if(!Current(ticket)||!fitReady||!fitEnabled||!ReferenceEquals(view,candidate)||!TrustedNavigation(core.Source))return;
            var json=await core.ExecuteScriptAsync(MeasureScript);
            if(!Current(ticket)||!fitReady||!fitEnabled||!ReferenceEquals(view,candidate)||!TrustedNavigation(core.Source))return;
            using var result=JsonDocument.Parse(json);
            var a=result.RootElement;
            if(a.ValueKind!=JsonValueKind.Array||a.GetArrayLength()!=4)return;
            var g=new OwnerDashboardFit.Geometry(a[0].GetDouble(),a[1].GetDouble(),a[2].GetDouble(),a[3].GetDouble());
            if(!OwnerDashboardFit.Valid(g))return;
            current=candidate.ZoomFactor;
            double next=OwnerDashboardFit.Next(current,g);
            if(Math.Abs(current-next)>.001)candidate.ZoomFactor=next;
            fitPage.Content="Fit: "+Math.Round(next*100)+"%";
            fitPage.ToolTip=next<=OwnerDashboardFit.MinZoom+.001&&OwnerDashboardFit.Overflows(g)
                ?"Minimum fit zoom reached. Maximize the window or use scrolling/actual size for a very long list."
                :"Fit page on. Automatically adjusts to the dashboard and window. Click to use actual size.";
        }
        catch{ /* Fit is presentation-only; keep the authenticated dashboard usable. */ }
        finally{fitMeasuring=false;}
    }

    private static CoreWebView2WebResourceResponse Denied(CoreWebView2Environment env,int status)=>
        env.CreateWebResourceResponse(new MemoryStream(Array.Empty<byte>()),status,status==401?"Unauthorized":"Forbidden","Cache-Control: no-store\r\n");

    private void QueueSessionFailure(long ticket,WebView2 source,string message)
    {
        Dispatcher.BeginInvoke(new Action(()=>{
            if(!Current(ticket)||!ReferenceEquals(view,source))return;
            ReleaseView();ShowMessage(message);UpdateButtons();
        }));
    }

    private async Task SignOutAsync()
    {
        if(!active||!allowed()||busy||lifetime==null)return;
        var ticket=generation;
        var op=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        operation=op;busy=true;
        // Stop authenticated requests before revoking and removing credentials.
        ReleaseView();ShowMessage("Removing your saved sign-in…");UpdateButtons();
        try
        {
            var message=await session.SignOutAsync(op.Token);
            if(Current(ticket))ShowMessage(message+" Sign in securely whenever you want to return.");
        }
        catch{if(Current(ticket))ShowMessage("Could not finish sign-out. Retry before sharing this Windows account.");}
        finally
        {
            if(ReferenceEquals(operation,op)){operation=null;busy=false;if(Current(ticket))UpdateButtons();}
            op.Dispose();
        }
    }

    internal void Stop()
    {
        active=false;generation++;attemptedRestore=false;
        var old=lifetime;lifetime=null;old?.Cancel();old?.Dispose();
        operation?.Cancel();operation=null;busy=false;
        ReleaseView();
        if(!allowed())Visibility=Visibility.Collapsed;
        UpdateButtons();
    }

    internal static string SelfTest()
    {
        if(!TrustedNavigation(OwnerNavigation.CenterUrl)||TrustedNavigation("https://accounts.google.com/")||
            TrustedNavigation("https://purple-bar-ea2d.cloudflareaccess.com/cdn-cgi/access/login")||
            TrustedNavigation("https://eclipse-owner.monzterrocks.workers.dev.attacker.invalid/")||
            TrustedNavigation("file:///C:/Windows/test")||TrustedNavigation("javascript:alert(1)"))
            throw new InvalidOperationException("Embedded dashboard origin regression");
        var panel=new OwnerEmbeddedPanel(()=>false);
        panel.Activate();
        if(panel.HasBrowser||panel.Visibility!=Visibility.Collapsed)throw new InvalidOperationException("Unauthorized WebView creation");
        panel.Stop();
        string runtime;
        try{runtime=CoreWebView2Environment.GetAvailableBrowserVersionString();}
        catch(WebView2RuntimeNotFoundException){runtime="Not installed (external browser fallback)";}
        return OwnerOAuthSession.SelfTest()+"\n"+OwnerDashboardFit.SelfTest()+"\nPASS: lazy dashboard, non-owner denial, strict request origin and WebView2 loader. Runtime: "+runtime;
    }
}
