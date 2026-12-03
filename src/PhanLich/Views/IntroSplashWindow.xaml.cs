using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace PhanLich.Views;

public partial class IntroSplashWindow : Window
{
    private MemoryStream? _gifBuffer;
    private GifBitmapDecoder? _decoder;
    private WriteableBitmap? _writeableBitmap;
    private byte[] _canvas = [];
    private byte[]? _restoreSnapshot;
    private int _canvasWidth;
    private int _canvasHeight;
    private int _canvasStride;

    private long[] _cumulativeEndMs = [];
    private long _totalLoopDurationMs;
    private int _renderedFrameIndex = -1;
    private byte _pendingDisposal;
    private Int32Rect _pendingDisposalRect;

    private Stopwatch? _stopwatch;
    private DispatcherTimer? _timer;
    private bool _finished;

    public event Action? IntroCompleted;

    public IntroSplashWindow()
    {
        InitializeComponent();
        Title = AppMetadata.AppName;
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!TryInitializeGif())
        {
            CompleteNow();
            return;
        }

        RenderFrameStep(0);
        _stopwatch = Stopwatch.StartNew();
        _timer = new DispatcherTimer(DispatcherPriority.Render, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(14)
        };
        _timer.Tick += OnTimerTick;
        _timer.Start();
    }

    private bool TryInitializeGif()
    {
        try
        {
            using var rawStream = OpenGifStream();
            if (rawStream is null) return false;

            _gifBuffer = new MemoryStream();
            rawStream.CopyTo(_gifBuffer);
            _gifBuffer.Position = 0;

            _decoder = new GifBitmapDecoder(_gifBuffer, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var frameCount = _decoder.Frames.Count;
            if (frameCount == 0) return false;

            var decoderMeta = _decoder.Metadata as BitmapMetadata;
            _canvasWidth = ReadMetaUShort(decoderMeta, "/logscrdesc/Width") ?? _decoder.Frames[0].PixelWidth;
            _canvasHeight = ReadMetaUShort(decoderMeta, "/logscrdesc/Height") ?? _decoder.Frames[0].PixelHeight;
            if (_canvasWidth <= 0 || _canvasHeight <= 0) return false;

            _canvasStride = _canvasWidth * 4;
            _canvas = new byte[_canvasStride * _canvasHeight];
            _writeableBitmap = new WriteableBitmap(_canvasWidth, _canvasHeight, 96, 96, PixelFormats.Pbgra32, null);

            IntroGifImage.Width = _canvasWidth;
            IntroGifImage.Height = _canvasHeight;
            IntroGifImage.Source = _writeableBitmap;

            _cumulativeEndMs = new long[frameCount];
            long running = 0;
            for (var i = 0; i < frameCount; i++)
            {
                var meta = _decoder.Frames[i].Metadata as BitmapMetadata;
                var delayCs = ReadMetaUShort(meta, "/grctlext/Delay") ?? 4;
                var delayMs = delayCs <= 1 ? 40 : delayCs * 10;
                running += delayMs;
                _cumulativeEndMs[i] = running;
            }
            _totalLoopDurationMs = Math.Max(running, 200);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static Stream? OpenGifStream()
    {
        // 1. Check external natie.gif next to executable or working directory (if user customizes it)
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "natie.gif"),
            Path.Combine(Directory.GetCurrentDirectory(), "natie.gif")
        };
        foreach (var path in candidates)
        {
            if (File.Exists(path))
                return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        }

        // 2. Load embedded WPF Resource (compiled directly inside PhanLich.exe)
        var resourceUri = new Uri("pack://application:,,,/Assets/natie.gif", UriKind.Absolute);
        return Application.GetResourceStream(resourceUri)?.Stream;
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        if (_finished || _decoder is null || _stopwatch is null) return;

        var elapsed = _stopwatch.ElapsedMilliseconds;
        var frameCount = _decoder.Frames.Count;

        if (elapsed >= _totalLoopDurationMs)
        {
            for (var i = _renderedFrameIndex + 1; i < frameCount; i++)
                RenderFrameStep(i);

            BeginSmoothExit();
            return;
        }

        var targetIdx = _renderedFrameIndex;
        while (targetIdx + 1 < frameCount && elapsed >= _cumulativeEndMs[targetIdx])
        {
            targetIdx++;
        }

        for (var i = _renderedFrameIndex + 1; i <= targetIdx; i++)
        {
            RenderFrameStep(i);
        }
    }

    private void RenderFrameStep(int index)
    {
        if (_decoder is null || _writeableBitmap is null || index < 0 || index >= _decoder.Frames.Count)
            return;

        // 1. Apply previous frame's GIF89a disposal rule before drawing current frame
        if (_renderedFrameIndex >= 0)
        {
            if (_pendingDisposal == 2)
            {
                ClearCanvasRect(_pendingDisposalRect);
            }
            else if (_pendingDisposal == 3 && _restoreSnapshot is not null)
            {
                Buffer.BlockCopy(_restoreSnapshot, 0, _canvas, 0, _canvas.Length);
            }
        }

        var frame = _decoder.Frames[index];
        var meta = frame.Metadata as BitmapMetadata;

        int left = ReadMetaUShort(meta, "/imgdesc/Left") ?? 0;
        int top = ReadMetaUShort(meta, "/imgdesc/Top") ?? 0;
        int fw = ReadMetaUShort(meta, "/imgdesc/Width") ?? frame.PixelWidth;
        int fh = ReadMetaUShort(meta, "/imgdesc/Height") ?? frame.PixelHeight;
        byte disposal = ReadMetaByte(meta, "/grctlext/Disposal") ?? 0;

        fw = Math.Min(fw, frame.PixelWidth);
        fh = Math.Min(fh, frame.PixelHeight);

        if (disposal == 3)
        {
            _restoreSnapshot ??= new byte[_canvas.Length];
            Buffer.BlockCopy(_canvas, 0, _restoreSnapshot, 0, _canvas.Length);
        }

        var converted = frame.Format == PixelFormats.Pbgra32
            ? (BitmapSource)frame
            : new FormatConvertedBitmap(frame, PixelFormats.Pbgra32, null, 0);

        var srcStride = converted.PixelWidth * 4;
        var srcPixels = new byte[srcStride * converted.PixelHeight];
        converted.CopyPixels(srcPixels, srcStride, 0);

        var maxRows = Math.Min(fh, _canvasHeight - top);
        var maxCols = Math.Min(fw, _canvasWidth - left);

        for (var y = 0; y < maxRows; y++)
        {
            if (top + y < 0) continue;
            var srcRowOffset = y * srcStride;
            var dstRowOffset = (top + y) * _canvasStride;

            for (var x = 0; x < maxCols; x++)
            {
                if (left + x < 0) continue;
                var sIdx = srcRowOffset + x * 4;
                var srcA = srcPixels[sIdx + 3];
                if (srcA == 0) continue;

                var dIdx = dstRowOffset + (left + x) * 4;
                if (srcA == 255)
                {
                    _canvas[dIdx] = srcPixels[sIdx];
                    _canvas[dIdx + 1] = srcPixels[sIdx + 1];
                    _canvas[dIdx + 2] = srcPixels[sIdx + 2];
                    _canvas[dIdx + 3] = 255;
                }
                else
                {
                    var invA = 255 - srcA;
                    _canvas[dIdx] = (byte)Math.Min(255, srcPixels[sIdx] + (_canvas[dIdx] * invA + 127) / 255);
                    _canvas[dIdx + 1] = (byte)Math.Min(255, srcPixels[sIdx + 1] + (_canvas[dIdx + 1] * invA + 127) / 255);
                    _canvas[dIdx + 2] = (byte)Math.Min(255, srcPixels[sIdx + 2] + (_canvas[dIdx + 2] * invA + 127) / 255);
                    _canvas[dIdx + 3] = (byte)Math.Min(255, srcA + (_canvas[dIdx + 3] * invA + 127) / 255);
                }
            }
        }

        _writeableBitmap.WritePixels(new Int32Rect(0, 0, _canvasWidth, _canvasHeight), _canvas, _canvasStride, 0);

        _renderedFrameIndex = index;
        _pendingDisposal = disposal;
        _pendingDisposalRect = new Int32Rect(
            Math.Clamp(left, 0, _canvasWidth),
            Math.Clamp(top, 0, _canvasHeight),
            Math.Max(0, maxCols),
            Math.Max(0, maxRows));
    }

    private void ClearCanvasRect(Int32Rect rect)
    {
        if (rect.Width <= 0 || rect.Height <= 0) return;
        var byteLen = rect.Width * 4;
        for (var y = rect.Y; y < rect.Y + rect.Height && y < _canvasHeight; y++)
        {
            Array.Clear(_canvas, y * _canvasStride + rect.X * 4, byteLen);
        }
    }

    private void BeginSmoothExit()
    {
        if (_finished) return;
        _timer?.Stop();

        var fade = new DoubleAnimation(1.0, 0.0, new Duration(TimeSpan.FromMilliseconds(150)));
        fade.Completed += (_, _) => CompleteNow();
        BeginAnimation(OpacityProperty, fade);
    }

    private void CompleteNow()
    {
        if (_finished) return;
        _finished = true;
        _timer?.Stop();
        IntroCompleted?.Invoke();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
            CompleteNow();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _timer?.Stop();
        _gifBuffer?.Dispose();
        _gifBuffer = null;
        if (!_finished)
        {
            _finished = true;
            IntroCompleted?.Invoke();
        }
    }

    private static ushort? ReadMetaUShort(BitmapMetadata? meta, string query)
    {
        if (meta is null || !meta.ContainsQuery(query)) return null;
        var raw = meta.GetQuery(query);
        return raw switch
        {
            ushort u => u,
            int iv when iv >= 0 => (ushort)iv,
            _ => null
        };
    }

    private static byte? ReadMetaByte(BitmapMetadata? meta, string query)
    {
        if (meta is null || !meta.ContainsQuery(query)) return null;
        var raw = meta.GetQuery(query);
        return raw switch
        {
            byte b => b,
            ushort u => (byte)u,
            _ => null
        };
    }
}
