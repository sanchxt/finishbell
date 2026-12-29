using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.DCommon;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DirectComposition;
using Vortice.DirectWrite;
using Vortice.DXGI;
using Vortice.Mathematics;
using Vortice.WIC;
using FeatureLevel = Vortice.Direct3D.FeatureLevel;
using Filter = Vortice.Direct3D11.Filter;
using PixelFormat = Vortice.DCommon.PixelFormat;

namespace Finishbell.Render;

[StructLayout(LayoutKind.Sequential)]
struct ShapeParams
{
    public Vector4 A, B;
    public float Ra, Rb, K, N;
    public Vector4 Glow;
    public float Opacity, Rim, Shadow, Scale;
    public Vector2 Size; public float HasB, Fill;
    public Vector4 Sweep;
}

/// <summary>Owns the device, the swap chain bound to the overlay window, and the final composite pass.</summary>
sealed class Gpu : IDisposable
{
    public readonly ID2D1DeviceContext D2D;
    public readonly IDWriteFactory DWrite;
    public readonly IWICImagingFactory Wic;
    readonly ID2D1Factory1 _d2dFactory;
    readonly ID3D11Device _dev; readonly ID3D11DeviceContext _ctx;
    readonly IDXGISwapChain2 _chain;
    readonly IDCompositionDevice _dcomp; readonly IDCompositionTarget _target; readonly IDCompositionVisual _visual;
    readonly ID3D11VertexShader _vs; readonly ID3D11PixelShader _ps; readonly ID3D11Buffer _cb; readonly ID3D11SamplerState _samp;
    readonly ID3D11Texture2D _content; readonly ID3D11ShaderResourceView _srv; readonly ID3D11RenderTargetView _rtv;
    readonly ID2D1Bitmap1 _contentTarget;
    public readonly int W, H; public readonly float Scale;

    public ID2D1Bitmap1 ContentTarget => _contentTarget;
    public ID2D1Factory1 Factory => _d2dFactory;

    public Gpu(nint hwnd, int w, int h, float scale)
    {
        W = w; H = h; Scale = scale;
        // Idle memory matters more here than peak throughput: one driver thread, no internal worker pool.
        var flags = DeviceCreationFlags.BgraSupport | DeviceCreationFlags.PreventInternalThreadingOptimizations;
        var type = Environment.GetEnvironmentVariable("FINISHBELL_WARP") == "1" ? DriverType.Warp : DriverType.Hardware;
        FeatureLevel[] levels = [FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0];
        if (D3D11.D3D11CreateDevice(null, type, flags, levels, out _dev!, out _ctx!).Failure)
            D3D11.D3D11CreateDevice(null, DriverType.Warp, flags, levels, out _dev!, out _ctx!).CheckError();

        using var dxgi = _dev.QueryInterface<IDXGIDevice1>();
        using var adapter = dxgi.GetAdapter();
        using var factory = adapter.GetParent<IDXGIFactory2>();
        var desc = new SwapChainDescription1
        {
            Width = (uint)w, Height = (uint)h, Format = Format.B8G8R8A8_UNorm, BufferCount = 2, BufferUsage = Usage.RenderTargetOutput,
            SampleDescription = new SampleDescription(1, 0), SwapEffect = SwapEffect.FlipSequential, AlphaMode = Vortice.DXGI.AlphaMode.Premultiplied,
            Scaling = Scaling.Stretch,
        };
        using (var c1 = factory.CreateSwapChainForComposition(_dev, desc)) _chain = c1.QueryInterface<IDXGISwapChain2>();

        _dcomp = DComp.DCompositionCreateDevice<IDCompositionDevice>(dxgi);
        _dcomp.CreateTargetForHwnd(hwnd, true, out _target!).CheckError();
        _visual = _dcomp.CreateVisual();
        _visual.SetContent(_chain).CheckError();
        _target.SetRoot(_visual).CheckError();
        _dcomp.Commit().CheckError();

        using (var bb = _chain.GetBuffer<ID3D11Texture2D>(0)) _rtv = _dev.CreateRenderTargetView(bb);
        _vs = _dev.CreateVertexShader(Resource("island.vs"));
        _ps = _dev.CreatePixelShader(Resource("island.ps"));
        _cb = _dev.CreateBuffer(new BufferDescription((uint)Marshal.SizeOf<ShapeParams>(), BindFlags.ConstantBuffer));
        _samp = _dev.CreateSamplerState(new SamplerDescription(Filter.MinMagMipPoint, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp));
        _content = _dev.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)w, (uint)h, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource));
        _srv = _dev.CreateShaderResourceView(_content);

        _d2dFactory = D2D1.D2D1CreateFactory<ID2D1Factory1>();
        using var d2dDev = _d2dFactory.CreateDevice(dxgi);
        D2D = d2dDev.CreateDeviceContext(DeviceContextOptions.None);
        D2D.SetDpi(96 * scale, 96 * scale);
        D2D.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Grayscale;
        using (var surf = _content.QueryInterface<IDXGISurface>())
            _contentTarget = D2D.CreateBitmapFromDxgiSurface(surf, new BitmapProperties1(new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96 * scale, 96 * scale, BitmapOptions.Target));
        DWrite = Vortice.DirectWrite.DWrite.DWriteCreateFactory<IDWriteFactory>();
        Wic = new IWICImagingFactory();
    }

    static byte[] Resource(string name)
    {
        using var s = typeof(Gpu).Assembly.GetManifestResourceStream(name)!;
        var b = new byte[s.Length]; s.ReadExactly(b); return b;
    }

    [DllImport("dcomp.dll")] static extern uint DCompositionWaitForCompositorClock(uint n, nint handles, uint ms);
    [DllImport("dcomp.dll")] static extern int DCompositionBoostCompositorClock(bool on);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    static bool _clock = true;

    /// <summary>
    /// Waits for the compositor's own tick. Pacing on the swap chain's waitable object lost every second
    /// frame about 45% of the time at 143 Hz; this loses roughly one in four hundred. See docs/performance.md.
    /// </summary>
    public void WaitForFrame()
    {
        if (_clock) try { DCompositionWaitForCompositorClock(0, 0, 100); return; } catch (EntryPointNotFoundException) { _clock = false; } // Windows 10
        DwmFlush();
    }
    public void Boost(bool on) { if (_clock) try { DCompositionBoostCompositorClock(on); } catch (EntryPointNotFoundException) { _clock = false; } }

    public void Begin() { D2D.Target = _contentTarget; D2D.BeginDraw(); D2D.Transform = Matrix3x2.Identity; D2D.Clear(new Color4(0, 0, 0, 0)); }

    public bool Present(ref ShapeParams p)
    {
        D2D.EndDraw();
        D2D.Target = null;
        _ctx.UpdateSubresource(p, _cb);
        _ctx.OMSetRenderTargets(_rtv);
        _ctx.RSSetViewport(0, 0, W, H);
        _ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        _ctx.VSSetShader(_vs); _ctx.PSSetShader(_ps);
        _ctx.PSSetConstantBuffer(0, _cb); _ctx.PSSetShaderResource(0, _srv); _ctx.PSSetSampler(0, _samp);
        _ctx.Draw(3, 0);
        _ctx.PSUnsetShaderResource(0);
        return _chain.Present(0, PresentFlags.None).Success;
    }

    /// <summary>Hands cached driver memory back once everything has settled.</summary>
    public void Trim()
    {
        using var d = _dev.QueryInterface<IDXGIDevice3>();
        _ctx.ClearState(); d.Trim();
    }

    public void Dispose()
    {
        foreach (IDisposable d in new IDisposable[] { _contentTarget, D2D, _d2dFactory, DWrite, Wic, _srv, _content, _rtv, _samp, _cb, _vs, _ps, _visual, _target, _dcomp, _chain }) d.Dispose();
        _ctx.ClearState(); _ctx.Flush(); _ctx.Dispose(); _dev.Dispose();
    }
}
