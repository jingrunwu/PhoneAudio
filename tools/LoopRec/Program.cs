using System.Globalization;
using System.Text.Json;
using NAudio.CoreAudioApi;
using NAudio.Wave;

// Acceptance helper only: records what the default Windows render endpoint is actually playing.
// It is NOT part of the Linked product and is never shipped with the app.
//
// Usage: LoopRec <seconds> [outputDirectory]
// The linked product must already be running and playing iPhone audio through the default
// multimedia endpoint. Output: loopback-default.wav + looprec-summary.json.
var seconds = args.Length > 0 ? double.Parse(args[0], CultureInfo.InvariantCulture) : 30d;
var outDir = args.Length > 1 ? args[1] : Path.Combine("runs", "looprec-" + DateTime.Now.ToString("HHmmss"));
Directory.CreateDirectory(outDir);

using var enumerator = new MMDeviceEnumerator();
using var render = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
var mix = render.AudioClient.MixFormat;
var isFloat32 = mix.Encoding == WaveFormatEncoding.IeeeFloat && mix.BitsPerSample == 32;
if (!isFloat32 && mix.Encoding == WaveFormatEncoding.Extensible && mix.BitsPerSample == 32 && mix is WaveFormatExtensible extensible)
{
    // Shared-mode Windows mix formats are usually WAVE_FORMAT_EXTENSIBLE with an IEEE float sub-format.
    isFloat32 = extensible.SubFormat == new Guid("00000003-0000-0010-8000-00aa00389b71");
}
if (!isFloat32)
{
    throw new InvalidOperationException(
        $"Default render endpoint is not 32-bit IEEE float ({mix}); this acceptance helper expects the Windows mix format seen on the test machine.");
}

var outFormat = new WaveFormat(mix.SampleRate, 16, mix.Channels);
var wavPath = Path.Combine(outDir, "loopback-default.wav");
using var writer = new WaveFileWriter(wavPath, outFormat);
using var loop = new WasapiLoopbackCapture(render);

long rawBytes = 0, dataCallbacks = 0, silentCallbacks = 0, pcmBytes = 0;
float peak = 0f;
string stoppedError = null;
using var done = new ManualResetEventSlim(false);

loop.DataAvailable += (_, e) =>
{
    if (e.BytesRecorded <= 0) return;
    Interlocked.Add(ref rawBytes, e.BytesRecorded);
    var samples = e.BytesRecorded / 4;
    var pcm = new byte[samples * 2];
    float p = 0f;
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

loop.RecordingStopped += (_, e) =>
{
    stoppedError = e.Exception?.Message;
    try { done.Set(); } catch { }
};

loop.StartRecording();
var start = DateTimeOffset.Now;
Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} looprec-start endpoint=\"{render.FriendlyName}\" id={render.ID} format={outFormat} wav={wavPath}");
var sw = System.Diagnostics.Stopwatch.StartNew();
while (sw.Elapsed.TotalSeconds < seconds)
{
    Thread.Sleep(1000);
    Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} t={sw.Elapsed.TotalSeconds:F1}s pcmBytes={Interlocked.Read(ref pcmBytes)} dataCb={Interlocked.Read(ref dataCallbacks)} silentCb={Interlocked.Read(ref silentCallbacks)} peak={peak:F4}");
}

try { loop.StopRecording(); } catch { }
done.Wait(2000);
var end = DateTimeOffset.Now;
var summary = new
{
    startedAt = start.ToString("O"),
    endedAt = end.ToString("O"),
    seconds,
    endpointName = render.FriendlyName,
    endpointId = render.ID,
    mixFormat = mix.ToString(),
    wav = wavPath,
    wavBytes = new FileInfo(wavPath).Length,
    dataCallbacks,
    silentCallbacks,
    peak,
    loopError = stoppedError
};
File.WriteAllText(
    Path.Combine(outDir, "looprec-summary.json"),
    JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} looprec-done {JsonSerializer.Serialize(summary)}");
