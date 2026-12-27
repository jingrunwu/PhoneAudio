using System.Globalization;
using System.Text.Json;
using NAudio.CoreAudioApi;
using NAudio.Wave;

// Diagnostic helper only: records a specified capture endpoint (for example the hidden
// "Microphone (iPhone A2DP SNK)" endpoint) so it can be compared with the default render
// loopback. It is NOT part of the PhoneAudio product and is never shipped with the app.
//
// Usage: CaptureRec <seconds> <outputDirectory> [endpoint name substring or endpoint ID]
// Output: hidden-capture.wav + capture-summary.json.
var seconds = args.Length > 0 ? double.Parse(args[0], CultureInfo.InvariantCulture) : 30d;
var outDir = args.Length > 1 ? args[1] : Path.Combine("runs", "capturerec-" + DateTime.Now.ToString("HHmmss"));
var wanted = args.Length > 2 ? args[2] : "iPhone A2DP SNK";
Directory.CreateDirectory(outDir);

using var enumerator = new MMDeviceEnumerator();
var active = enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
MMDevice device = null;
// The iPhone A2DP capture endpoint is hidden from normal capture endpoint enumeration.
// It must be opened by its endpoint ID (from the capture-endpoint-found log line) or
// located through the render-session marker used by the product.
if (wanted.StartsWith("{", StringComparison.Ordinal))
{
    try
    {
        var hidden = enumerator.GetDevice(wanted);
        if (hidden != null && hidden.State == DeviceState.Active)
        {
            device = hidden;
        }
    }
    catch
    {
        // Fall through to active enumeration and diagnostic output.
    }
}
if (device == null)
{
    foreach (var candidate in active)
    {
        if (string.Equals(candidate.ID, wanted, StringComparison.OrdinalIgnoreCase) ||
            candidate.FriendlyName.Contains(wanted, StringComparison.OrdinalIgnoreCase))
        {
            device = candidate;
            break;
        }
    }
}
if (device == null)
{
    Console.Error.WriteLine("Capture endpoint not found: " + wanted);
    Console.Error.WriteLine("The iPhone A2DP capture endpoint is hidden from enumeration; pass its full endpoint ID.");
    foreach (var candidate in active)
        Console.Error.WriteLine("  " + candidate.ID + " | " + candidate.FriendlyName);
    return 2;
}

using var capture = new WasapiCapture(device);
var inFormat = capture.WaveFormat;

static bool IsFloat32(WaveFormat format)
{
    if (format.Encoding == WaveFormatEncoding.IeeeFloat && format.BitsPerSample == 32) return true;
    return format.Encoding == WaveFormatEncoding.Extensible && format.BitsPerSample == 32 &&
           format is WaveFormatExtensible ext &&
           ext.SubFormat == new Guid("00000003-0000-0010-8000-00aa00389b71");
}

var isFloat = IsFloat32(inFormat);
var isPcm16 = inFormat.Encoding == WaveFormatEncoding.Pcm && inFormat.BitsPerSample == 16;
if (!isFloat && !isPcm16)
{
    Console.Error.WriteLine("Unsupported capture format: " + inFormat);
    return 3;
}

var outFormat = new WaveFormat(inFormat.SampleRate, 16, inFormat.Channels);
var wavPath = Path.Combine(outDir, "hidden-capture.wav");
using var writer = new WaveFileWriter(wavPath, outFormat);
var callbackGaps = new List<object>();
long rawBytes = 0, dataCallbacks = 0, silentCallbacks = 0, pcmBytes = 0, callbackGapCount = 0;
float peak = 0f;
string stoppedError = null;
long previousTicks = 0;
var sw = System.Diagnostics.Stopwatch.StartNew();
using var done = new ManualResetEventSlim(false);

capture.DataAvailable += (_, e) =>
{
    if (e.BytesRecorded <= 0) return;
    Interlocked.Add(ref rawBytes, e.BytesRecorded);
    var nowTicks = System.Diagnostics.Stopwatch.GetTimestamp();
    var previous = Interlocked.Exchange(ref previousTicks, nowTicks);
    if (previous != 0)
    {
        var gapMs = (nowTicks - previous) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        if (gapMs >= 150.0)
        {
            Interlocked.Increment(ref callbackGapCount);
            lock (callbackGaps)
            {
                if (callbackGaps.Count < 5000)
                {
                    callbackGaps.Add(new
                    {
                        tSec = Math.Round(sw.Elapsed.TotalSeconds, 3),
                        gapMs = Math.Round(gapMs, 3)
                    });
                }
            }
        }
    }

    var samples = e.BytesRecorded / (inFormat.BitsPerSample / 8);
    if (samples > int.MaxValue / 2)
    {
        return;
    }
    var pcm = new byte[samples * 2];
    float p = 0f;
    if (isFloat)
    {
        for (var i = 0; i < samples; i++)
        {
            var v = BitConverter.ToSingle(e.Buffer, i * 4);
            var a = Math.Abs(v);
            if (a > p) p = a;
            var s = (int)MathF.Round(Math.Clamp(v, -1f, 1f) * short.MaxValue);
            if (s > short.MaxValue) s = short.MaxValue;
            if (s < short.MinValue) s = short.MinValue;
            pcm[i * 2] = (byte)(s & 0xFF);
            pcm[i * 2 + 1] = (byte)((s >> 8) & 0xFF);
        }
    }
    else
    {
        for (var i = 0; i < samples; i++)
        {
            var v = BitConverter.ToInt16(e.Buffer, i * 2);
            var a = Math.Abs(v / 32768f);
            if (a > p) p = a;
            pcm[i * 2] = e.Buffer[i * 2];
            pcm[i * 2 + 1] = e.Buffer[i * 2 + 1];
        }
    }

    lock (writer)
    {
        writer.Write(pcm, 0, pcm.Length);
        pcmBytes += pcm.Length;
    }

    if (p > 0.00001f)
    {
        Interlocked.Increment(ref dataCallbacks);
        if (p > peak) peak = p;
    }
    else
    {
        Interlocked.Increment(ref silentCallbacks);
    }
};

capture.RecordingStopped += (_, e) =>
{
    stoppedError = e.Exception?.Message;
    try { done.Set(); } catch { }
};

capture.StartRecording();
var start = DateTimeOffset.Now;
Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} capturerec-start endpoint=\"{device.FriendlyName}\" id={device.ID} format={inFormat} wav={wavPath}");
var runSw = System.Diagnostics.Stopwatch.StartNew();
while (runSw.Elapsed.TotalSeconds < seconds)
{
    Thread.Sleep(1000);
    Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} t={runSw.Elapsed.TotalSeconds:F1}s pcmBytes={Interlocked.Read(ref pcmBytes)} dataCb={Interlocked.Read(ref dataCallbacks)} silentCb={Interlocked.Read(ref silentCallbacks)} peak={peak:F4} cbGapCount={Interlocked.Read(ref callbackGapCount)}");
}

try { capture.StopRecording(); } catch { }
done.Wait(2000);
var end = DateTimeOffset.Now;
var summary = new
{
    startedAt = start.ToString("O"),
    endedAt = end.ToString("O"),
    seconds,
    endpointName = device.FriendlyName,
    endpointId = device.ID,
    captureFormat = inFormat.ToString(),
    wav = wavPath,
    wavBytes = new FileInfo(wavPath).Length,
    rawBytes,
    pcmBytes,
    dataCallbacks,
    silentCallbacks,
    peak,
    callbackGapCount,
    callbackGaps,
    captureError = stoppedError
};
File.WriteAllText(
    Path.Combine(outDir, "capture-summary.json"),
    JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} capturerec-done {JsonSerializer.Serialize(summary)}");
return 0;
