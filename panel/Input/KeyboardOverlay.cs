using System.Runtime.InteropServices;
using Windows.Graphics;

namespace AmtPtpControlPanel.WinUI3;

internal sealed class KeyboardOverlay : InputPopup
{
    readonly List<StickerKey> keys;
    int width, height, gripSize;
    nint monitor;
    double displayDpi;
    const int DisplayRefreshTimer = 5;
    int scalePercent;
    Rect workArea;
    int Gap => Math.Max(1,gripSize/5);
    Rect GripBounds => new Rect{Left=width-gripSize, Right=width, Top=0, Bottom=gripSize};
    int KeyboardTop => positioning ? gripSize+Gap : 0;
    int WindowHeight => KeyboardTop+height;
    [DllImport("user32")] static extern bool GetWindowRect(nint hwnd,out Rect rect);
    readonly double fallbackScale;
    const double CornerRadiusMm=10; // Approximation of the USB-C model's outer corner.
    nint font, keyOutline;
    readonly uint accent,background,foreground,cap;
    StickerKey? hover, modifierContact;
    bool touching, idle=true, fadeIdle;
    int transparencyPercent;
    public const int DefaultIdleDimming=85;
    public const int DefaultFadeDurationMs=1000;
    public const int DefaultTransparency=10;
    public const int DefaultScale=60;
    int idleFadePercent=DefaultIdleDimming, fadeDurationMs=DefaultFadeDurationMs;
    const int FadeTimer=3;
    long fadeStarted;
    double fadeProgress;
    bool positioning, dragging;
    Point grab;


    [DllImport("user32")] static extern nint SetCapture(nint hwnd);
    [DllImport("user32")] static extern nint GetCapture();
    [DllImport("user32")] static extern bool ReleaseCapture();
    [DllImport("user32")] static extern nuint SetTimer(nint hwnd,nuint id,uint milliseconds,nint callback);
    [DllImport("user32")] static extern bool KillTimer(nint hwnd,nuint id);
    [DllImport("user32")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32")] static extern nint LoadCursorW(nint module,nint id);
    [DllImport("user32")] static extern nint SetCursor(nint cursor);

    [DllImport("user32")] static extern nint SetWindowLongPtrW(nint hwnd,int index,nint value);
    [DllImport("user32")] static extern bool SetLayeredWindowAttributes(nint hwnd,uint color,byte alpha,uint flags);
    [DllImport("user32")] static extern bool InvalidateRect(nint hwnd,nint rect,bool erase);
    [DllImport("user32")] static extern bool ValidateRect(nint hwnd,nint rect);
    [DllImport("gdi32")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] static extern nint CreateCompatibleBitmap(nint dc, int width, int height);
    [DllImport("gdi32")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32")] static extern bool BitBlt(nint target, int x, int y, int width, int height, nint source, int sx, int sy, uint operation);
    [DllImport("user32")] static extern nint GetDC(nint hwnd);
    [DllImport("user32")] static extern int ReleaseDC(nint hwnd,nint dc);
    [DllImport("user32")] static extern int FillRect(nint dc,in Rect rect,nint brush);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int DrawText(nint dc,string text,int length,in Rect rect,uint flags);
    [DllImport("gdi32")] static extern nint GetStockObject(int index);
    [DllImport("gdi32")] static extern uint SetDCBrushColor(nint dc,uint color);
    [DllImport("gdi32")] static extern uint SetTextColor(nint dc,uint color);
    [DllImport("gdi32")] static extern int SetBkMode(nint dc,int mode);
    [DllImport("gdi32")] static extern nint SelectObject(nint dc,nint obj);
    [DllImport("gdi32")] static extern bool DeleteObject(nint obj);
    [DllImport("gdi32",CharSet=CharSet.Unicode)] static extern nint CreateFont(int h,int w,int angle,int orientation,int weight,uint italic,uint underline,uint strike,uint charset,uint precision,uint clip,uint quality,uint pitch,string face);
    [DllImport("user32")] static extern bool ScreenToClient(nint hwnd,ref Point point);

    [DllImport("user32")] static extern nint MonitorFromPoint(Point point,uint flags);
    [DllImport("user32")] static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport("shcore")] static extern int GetDpiForMonitor(nint monitor,int type,out uint x,out uint y);
    [StructLayout(LayoutKind.Sequential)] struct MonitorInfo
    {
        public int Size;
        public Rect Bounds,Work;
        public uint Flags;
    }
    [DllImport("user32", CharSet=CharSet.Unicode)] static extern bool GetMonitorInfo(nint monitor,ref MonitorInfo info);
    [DllImport("gdi32")] static extern nint CreateRoundRectRgn(int left,int top,int right,int bottom,int ellipseWidth,int ellipseHeight);
    [DllImport("gdi32")] static extern int CombineRgn(nint target,nint first,nint second,int mode);
    [DllImport("user32")] static extern int SetWindowRgn(nint hwnd,nint region,bool redraw);

    double EffectiveDpi(nint display)
    {
        const int effectiveDpi = 0; // Includes the Windows Scale setting for this monitor.
        return GetDpiForMonitor(display, effectiveDpi, out uint dpi, out _) == 0 && dpi > 0
            ? dpi : 96 * fallbackScale;
    }

    void SizeForDisplay(nint display,int availableWidth,int availableHeight)
    {
        monitor=display;
        displayDpi=EffectiveDpi(display);
        double pixelsPerMm=Math.Min(displayDpi/25.4*scalePercent/100,Math.Min(availableWidth/Surface.WidthMm,availableHeight/(Surface.DepthMm+10)));
        width=Math.Max(1,(int)Math.Round(Surface.WidthMm*pixelsPerMm));
        height=Math.Max(1,(int)Math.Round(Surface.DepthMm*pixelsPerMm));
        gripSize=Math.Max(1,(int)Math.Round(8*pixelsPerMm));
        var newFont=CreateFont(-Math.Max(1,(int)Math.Round(3.6*pixelsPerMm)),0,0,0,400,0,0,0,1,0,0,5,0,"Segoe UI");
        if(font!=0)DeleteObject(font);
        font=newFont;

        UpdateShape();
    }

    [DllImport("gdi32")] static extern int SelectClipRgn(nint dc,nint region);

    void UpdateShape()
    {
        int diameter=(int)Math.Round(2*CornerRadiusMm*width/Surface.WidthMm);
        var region=CreateRoundRectRgn(0,KeyboardTop,width+1,WindowHeight+1,diameter,diameter);
        // Clip the key field to an inset copy of the trackpad outline. Only the
        // four outward-facing corners intersect the curve.
        int left=(int)(keys.Min(k=>k.Bounds.Left)*width/Surface.WidthMm);
        int right=(int)(keys.Max(k=>k.Bounds.Right)*width/Surface.WidthMm);
        int top=(int)(keys.Min(k=>k.Bounds.Top)*height/Surface.DepthMm);
        int bottom=(int)(keys.Max(k=>k.Bounds.Bottom)*height/Surface.DepthMm);
        if(keyOutline!=0)DeleteObject(keyOutline);
        keyOutline=CreateRoundRectRgn(left,KeyboardTop+top,right+1,KeyboardTop+bottom+1,
            Math.Max(1,diameter-2*left),Math.Max(1,diameter-top-(height-bottom)));
        if(positioning && region!=0)
        {
            var r=GripBounds;
            var tab=CreateRoundRectRgn(r.Left,r.Top,r.Right+1,r.Bottom+1,gripSize/2,gripSize/2);
            if(tab!=0){CombineRgn(region,region,tab,2);DeleteObject(tab);} // RGN_OR
        }
        // Windows owns the region after SetWindowRgn succeeds.
        if(region!=0 && SetWindowRgn(handle,region,true)==0)DeleteObject(region);
    }
    public KeyboardOverlay(List<StickerKey> keys, RectInt32 area, double scale, bool dark, uint accent,int scalePercent=DefaultScale,int transparency=DefaultTransparency)
        : base("Floating keyboard",Layered|0x20)
    {
        this.keys=keys;this.accent=accent;
        background=dark?0x242424u:0xF4F4F4u;foreground=dark?0xFFFFFFu:0x171717u;
        cap=dark?0x404040u:0xFFFFFFu;
        fallbackScale=scale;
        this.scalePercent=scalePercent;
        workArea=new Rect{Left=area.X,Top=area.Y,Right=area.X+area.Width,Bottom=area.Y+area.Height};
        var center=new Point{X=area.X+area.Width/2,Y=area.Y+area.Height/2};
        SizeForDisplay(MonitorFromPoint(center,2),area.Width,area.Height);
        SetTransparency(transparency);
        SetWindowPos(handle,-1,area.X+Math.Max(0,area.Width-width-16),area.Y+Math.Max(0,area.Height-height-16),width,height,0x10);
    }
    void SetTransparency(int percent)
    {
        transparencyPercent=percent;
        UpdateOpacity();
    }
    public enum Preview { None, Active, IdleDimming, FadeDuration }
    const int PreviewFadeTimer = 6;
    Preview preview;
    long previewFadeStarted;

    public void SetPreview(Preview value)
    {
        if (preview == value) return;
        KillTimer(handle, PreviewFadeTimer);
        preview = value;
        if (value == Preview.FadeDuration) StartPreviewFade();
        UpdateOpacity();
    }

    void StartPreviewFade()
    {
        previewFadeStarted = Environment.TickCount64;
        if (SetTimer(handle, PreviewFadeTimer, 16, 0) == 0)
            previewFadeStarted -= fadeDurationMs;
    }

    double PreviewFadeProgress => Math.Clamp(
        (Environment.TickCount64 - previewFadeStarted) / (double)fadeDurationMs, 0, 1);

    bool gestureDimmed;
    public void SetGestureDimmed(bool value)
    {
        if(gestureDimmed==value)return;
        gestureDimmed=value;
        if(value)Highlight(null);
        UpdateOpacity();
    }

    static double SmoothFade(double progress) => progress * progress * (3 - 2 * progress);

    void UpdateOpacity()
    {
        double opacity=255*(100-transparencyPercent)/100.0;
        if (preview == Preview.IdleDimming) opacity *= 1 - idleFadePercent / 100.0;
        else if (preview == Preview.FadeDuration)
        {
            double t = PreviewFadeProgress;
            opacity *= 1 - SmoothFade(t) * idleFadePercent / 100;
        }
        else if (preview == Preview.None)
        {
            if (gestureDimmed) opacity *= 0.45;
            else if (fadeIdle && !positioning) opacity *= 1 - fadeProgress * idleFadePercent / 100;
        }
        SetLayeredWindowAttributes(handle,0,(byte)Math.Round(opacity),2);
    }
    public void SetIdleFade(bool enabled,int amount,int durationMs)
    {
        fadeIdle=enabled;
        idleFadePercent=amount;
        bool replay = preview == Preview.FadeDuration && durationMs != fadeDurationMs && PreviewFadeProgress >= 1;
        fadeDurationMs=durationMs;
        if (replay) StartPreviewFade();
        if(idle) SetFadeProgress(enabled && !positioning ? 1 : 0);
        UpdateOpacity();
    }
    void SetFadeProgress(double value)
    {
        KillTimer(handle,FadeTimer);
        fadeProgress=value;
    }
    public void SetTouching(bool value)
    {
        if(touching==value)return;
        touching=value;
        KillTimer(handle,2);
        if(value){idle=false;SetFadeProgress(0);UpdateOpacity();}
        else SetTimer(handle,2,800,0);
    }

    public void SetAppearance(int newScale,int transparency)
    {
        SetTransparency(transparency);
        if(scalePercent==newScale)return;
        scalePercent=newScale;
        ResizeOnCurrentDisplay(true);
    }

    void ResizeOnCurrentDisplay(bool force = false)
    {
        nint display = MonitorFromWindow(handle, 2);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(display, ref info) || !GetWindowRect(handle, out var bounds)) return;
        if (!force && monitor == display && displayDpi == EffectiveDpi(display) && workArea.Equals(info.Work)) return;
        workArea = info.Work;
        SizeForDisplay(display,workArea.Right-workArea.Left,workArea.Bottom-workArea.Top);
        int x=Math.Clamp(bounds.Left,workArea.Left,workArea.Right-width);
        int y=Math.Clamp(bounds.Top,workArea.Top,workArea.Bottom-WindowHeight);
        SetWindowPos(handle,0,x,y,width,WindowHeight,0x14);
        InvalidateRect(handle,0,false);
    }
    const int LegendTimer=4;
    bool capsLockOn, shown;

    nint arabicLayout;
    readonly Dictionary<string, string> arabicLetters = new();

    void RefreshLegends()
    {
        bool current=KeyOutput.CapsLockOn;
        var layout = ArabicKeyboardLayout.ForForegroundWindow();
        if (current == capsLockOn && layout == arabicLayout) return;
        if (layout != arabicLayout)
        {
            arabicLayout = layout;
            arabicLetters.Clear();
            foreach (var key in keys)
                if (ArabicKeyboardLayout.Letter(key.Name, layout) is string letter)
                    arabicLetters[key.Name] = letter;
        }
        capsLockOn=current;
        InvalidateRect(handle,0,false);
    }

    string DisplayLabel(StickerKey key)
    {
        if (arabicLetters.TryGetValue(key.Name, out var letter)) return letter;
        if(key.Name=="MODE")return "MODE";
        if(key.Name.Length==1 && key.Name[0] is >= 'A' and <= 'Z')
            return capsLockOn ? key.Name : key.Name.ToLowerInvariant();
        return key.Label;
    }

    public void SetVisible(bool visible)
    {
        if(shown==visible)return;
        shown=visible;
        if(visible)
        {
            ResizeOnCurrentDisplay();
            RefreshLegends();
            SetTimer(handle,LegendTimer,150,0);
        }
        else
        {
            KillTimer(handle,LegendTimer);
            EndInteraction();
        }
        ShowWindow(handle,visible ? 8 : 0); // SW_SHOWNA keeps the typing destination focused.
    }
    public void Highlight(StickerKey? key,StickerKey? modifier=null)
    {
        if(hover==key && modifierContact==modifier)return;
        modifierContact=modifier;
        hover=key;
        InvalidateRect(handle,0,false);
    }
    public void SetPositioning(bool value)
    {
        if(positioning==value)return;
        EndInteraction();
        int previousTop=KeyboardTop;
        positioning=value;
        SetWindowLongPtrW(handle,-20,NoActivate|ToolWindow|Layered|8|(value?0:0x20));
        UpdateShape();
        GetWindowRect(handle,out var bounds);
        int x=Math.Clamp(bounds.Left,workArea.Left,Math.Max(workArea.Left,workArea.Right-width));
        int y=Math.Clamp(bounds.Top+previousTop-KeyboardTop,workArea.Top,workArea.Bottom-WindowHeight);
        SetWindowPos(handle,-1,x,y,width,WindowHeight,0x30);
        SetFadeProgress(idle && fadeIdle && !positioning ? 1 : 0);
        UpdateOpacity();
        InvalidateRect(handle,0,false);
    }
    protected override nint Message(nint w,uint m,nint a,nint b)
    {
        if (m is 0x02E0 or 0x007E or 0x001A) // WM_DPICHANGED, WM_DISPLAYCHANGE, WM_SETTINGCHANGE
        {
            // Recheck after Windows has finished moving the window or changing the work area.
            SetTimer(w, DisplayRefreshTimer, 1, 0);
        }
        if (m == 0x113 && a == DisplayRefreshTimer)
        {
            KillTimer(w, DisplayRefreshTimer);
            ResizeOnCurrentDisplay();
            return 0;
        }
        if(m==0x113 && a==LegendTimer)
        {
            RefreshLegends();
            return 0;
        }
        if(m==0x113 && a==2)
        {
            KillTimer(w,2);
            if(!touching)
            {
                idle=true;
                if(fadeIdle && !positioning)
                {
                    fadeStarted=Environment.TickCount64;
                    if(SetTimer(w,FadeTimer,16,0)==0){fadeProgress=1;UpdateOpacity();}
                }
            }
            return 0;
        }
        if (m==0x113 && a==PreviewFadeTimer)
        {
            if (preview != Preview.FadeDuration || PreviewFadeProgress >= 1)
                KillTimer(w, PreviewFadeTimer);
            UpdateOpacity();
            return 0;
        }
        if(m==0x113 && a==FadeTimer)
        {
            if(!idle || touching || positioning || !fadeIdle)return 0;
            double t=Math.Clamp((Environment.TickCount64-fadeStarted)/(double)fadeDurationMs,0,1);
            fadeProgress = SmoothFade(t);
            if(t>=1)KillTimer(w,FadeTimer);
            UpdateOpacity();
            return 0;
        }
        if(m==0x84) return positioning ? 1 : -1;
        if(m==0x20 && positioning && GetCursorPos(out var cursor))
        {
            ScreenToClient(w,ref cursor);
            SetCursor(LoadCursorW(0, OnGrip(cursor) ? 32646 : 32512));
            return 1;
        }
        if(m==0x201 && positioning)
        {
            grab=new Point{X=(short)((long)b & 65535),Y=(short)((long)b>>16)};
            if(!OnGrip(grab))return 0;
            dragging=true;
            SetCapture(w);
            // A non-activating popup cannot rely on receiving mouse moves
            // outside its bounds. Track the physical drag across other windows.
            SetTimer(w,1,16,0);
            return 0;
        }
        if(m==0x113 && a==1 && dragging)
        {
            if(GetAsyncKeyState(1)>=0) EndInteraction();
            else if(GetCursorPos(out var pt))
            {
                nint display=MonitorFromPoint(pt,2);
                if(display!=monitor)
                {
                    var info=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};
                    if(GetMonitorInfo(display,ref info))
                    {
                        workArea=info.Work;
                        int oldWidth=width, oldHeight=height;
                        SizeForDisplay(display,info.Work.Right-info.Work.Left,info.Work.Bottom-info.Work.Top);
                        grab.X=grab.X*width/oldWidth;
                        grab.Y=grab.Y*height/oldHeight;
                    }
                }
                SetWindowPos(w,0,Math.Clamp(pt.X-grab.X,workArea.Left,Math.Max(workArea.Left,workArea.Right-width)),Math.Clamp(pt.Y-grab.Y,workArea.Top,workArea.Bottom-WindowHeight),width,WindowHeight,0x14);
            }
            return 0;
        }
        if(m==0x202)
        {
            EndInteraction();
            return 0;
        }
        if(m==0x215 || m==0x1F) EndInteraction();
        if(m==0x14)return 1;
        if(m==0x0F)
        {
            var dc=GetDC(w);
            var buffer = CreateCompatibleDC(dc);
            var bitmap = CreateCompatibleBitmap(dc, width, WindowHeight);
            if (buffer == 0 || bitmap == 0)
            {
                if (buffer != 0) DeleteDC(buffer);
                if (bitmap != 0) DeleteObject(bitmap);
                try { Paint(dc); } finally { ReleaseDC(w,dc); ValidateRect(w,0); }
                return 0;
            }
            var previous = SelectObject(buffer, bitmap);
            try
            {
                Paint(buffer);
                BitBlt(dc,0,0,width,WindowHeight,buffer,0,0,0x00CC0020);
            }
            finally
            {
                SelectObject(buffer,previous);
                DeleteObject(bitmap);
                DeleteDC(buffer);
                ReleaseDC(w,dc);
                ValidateRect(w,0);
            }
            return 0;
        }
        return base.Message(w,m,a,b);
    }
    bool OnGrip(Point p) => p.X>=GripBounds.Left && p.X<GripBounds.Right && p.Y>=GripBounds.Top && p.Y<GripBounds.Bottom;
    void EndInteraction()
    {
        if(dragging)KillTimer(handle,1);
        dragging=false;
        if(GetCapture()==handle)ReleaseCapture();
    }
    void Paint(nint dc)
    {
        var brush=GetStockObject(18);
        var previous=SelectObject(dc,font);
        SetBkMode(dc,1);
        void Box(Rect rect,uint color){SetDCBrushColor(dc,color);FillRect(dc,in rect,brush);}
        void Label(Rect rect,string label,uint color,uint align){
            SetTextColor(dc,color);DrawText(dc,label,-1,in rect,0x824|align);
        }
        Box(new Rect{Top=KeyboardTop,Right=width,Bottom=WindowHeight},background);
        SelectClipRgn(dc,keyOutline);
        foreach(var key in keys)
        {
            var b=key.Bounds;
            var r=new Rect{Left=(int)(b.Left*width/Surface.WidthMm),Right=(int)(b.Right*width/Surface.WidthMm),
                Top=KeyboardTop+(int)(b.Top*height/Surface.DepthMm),Bottom=KeyboardTop+(int)(b.Bottom*height/Surface.DepthMm)};
            bool highlighted=key==hover || key==modifierContact;
            Box(r,highlighted?accent:cap);
            Label(r,DisplayLabel(key),highlighted?(foreground==0xFFFFFFu?0u:0xFFFFFFu):foreground,1);
        }
        SelectClipRgn(dc,0);
        if(positioning)
        {
            var grip=GripBounds;
            Box(grip,background);
            int dot=Math.Max(2,gripSize/12);
            for(int row=-1;row<=1;row++)
                for(int col=-1;col<=1;col++)
                {
                    int x=grip.Left+gripSize/2+col*2*dot-dot/2;
                    int y=grip.Top+gripSize/2+row*2*dot-dot/2;
                    Box(new Rect{Left=x,Top=y,Right=x+dot,Bottom=y+dot},foreground);
                }
        }
        SelectObject(dc,previous);
    }
    public override void Dispose(){EndInteraction();base.Dispose();DeleteObject(font);DeleteObject(keyOutline);}
}
