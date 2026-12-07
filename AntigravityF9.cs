using System;
using System.IO;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Drawing;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using Microsoft.Win32;

// ==============================================================================
// COM INTERFACES: WASAPI Core Audio API (Para registro en Mezclador de Windows)
// ==============================================================================
[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
public class MMDeviceEnumeratorComObject { }

[Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IMMDeviceEnumerator {
    int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr ppDevices);
    int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppDevice);
    int GetDevice(string pwstrId, out IMMDevice ppDevice);
    int RegisterEndpointNotificationCallback(IntPtr pClient);
    int UnregisterEndpointNotificationCallback(IntPtr pClient);
}

[Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IMMDevice {
    int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
    int OpenPropertyStore(int stgmAccess, out IntPtr ppProperties);
    int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
    int GetState(out int pdwState);
}

[Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IAudioClient {
    int Initialize(int ShareMode, int StreamFlags, long hnsBufferDuration, long hnsPeriodicity, [In] IntPtr pFormat, ref Guid AudioSessionGuid);
    int GetBufferSize(out uint pNumBufferFrames);
    int GetStreamLatency(out long phnsLatency);
    int GetCurrentPadding(out uint pNumPaddingFrames);
    int IsFormatSupported(int ShareMode, [In] IntPtr pFormat, out IntPtr ppClosestMatch);
    int GetMixFormat(out IntPtr ppDeviceFormat);
    int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);
    int Start();
    int Stop();
    int Reset();
    int SetEventHandle(IntPtr eventHandle);
    int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
}

[Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IAudioSessionControl {
    int GetState(out int pRetVal);
    int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
    int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string Value, ref Guid EventContext);
    int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
    int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string Value, ref Guid EventContext);
    int GetGroupingParam(out Guid pRetVal);
    int SetGroupingParam(ref Guid Override, ref Guid EventContext);
    int RegisterAudioSessionNotification(IntPtr NewNotifications);
    int UnregisterAudioSessionNotification(IntPtr NewNotifications);
}

// ==============================================================================
// WASAPI SESSION HOLDER: Mantiene la presencia continua en el Mezclador de Windows
// ==============================================================================
public static class AudioSessionHolder {
    private static IAudioClient _audioClient;

    public static bool StartSession(string displayName, string iconPath) {
        try {
            var enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
            IMMDevice dev;
            if (enumerator.GetDefaultAudioEndpoint(0, 1, out dev) != 0) return false;

            Guid iidAudioClient = new Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
            object acObj;
            if (dev.Activate(ref iidAudioClient, 1, IntPtr.Zero, out acObj) != 0) return false;
            _audioClient = (IAudioClient)acObj;

            IntPtr pMixFormat;
            _audioClient.GetMixFormat(out pMixFormat);

            Guid sessionGuid = Guid.Empty;
            _audioClient.Initialize(0, 0, 10000000, 0, pMixFormat, ref sessionGuid);

            Guid iidSessionCtrl = new Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD");
            object scObj;
            _audioClient.GetService(ref iidSessionCtrl, out scObj);
            var sessionCtrl = (IAudioSessionControl)scObj;

            Guid emptyGuid = Guid.Empty;
            if (!string.IsNullOrEmpty(displayName)) sessionCtrl.SetDisplayName(displayName, ref emptyGuid);
            if (!string.IsNullOrEmpty(iconPath) && File.Exists(iconPath)) sessionCtrl.SetIconPath(iconPath, ref emptyGuid);

            _audioClient.Start();
            return true;
        } catch {
            return false;
        }
    }
}

// ==============================================================================
// WINMM WAVE-OUT PLAYER: Motor de reproducción direccionable a cualquier dispositivo
// ==============================================================================
// ==============================================================================
// AGY EQ: Ecualizador de filtros Biquad IIR nativo en C# (Ultra-rÃ¡pido ~0.02ms)
// ==============================================================================
public static class AgyEQ {
    public static void Apply(byte[] wavBytes, string preset) {
        if (preset == null || preset == "off" || wavBytes == null || wavBytes.Length < 48) return;
        if (wavBytes[0] != 'R' || wavBytes[1] != 'I' || wavBytes[2] != 'F' || wavBytes[3] != 'F') return;

        int sampleRate   = BitConverter.ToInt32(wavBytes, 24);
        short bitsPerSample = BitConverter.ToInt16(wavBytes, 34);
        short numChannels   = BitConverter.ToInt16(wavBytes, 22);
        if (sampleRate <= 0 || bitsPerSample != 16 || numChannels != 1) return;

        int dataOffset = 12;
        while (dataOffset < wavBytes.Length - 8) {
            if (wavBytes[dataOffset] == 'd' && wavBytes[dataOffset + 1] == 'a' && wavBytes[dataOffset + 2] == 't' && wavBytes[dataOffset + 3] == 'a') {
                dataOffset += 8;
                break;
            }
            int chunkSize = BitConverter.ToInt32(wavBytes, dataOffset + 4);
            if (chunkSize < 0) { dataOffset = 44; break; }
            dataOffset += 8 + chunkSize;
        }
        if (dataOffset >= wavBytes.Length) dataOffset = 44;

        int numSamples = (wavBytes.Length - dataOffset) / 2;
        if (numSamples < 10) return;

        double[] s = new double[numSamples];
        for (int i = 0; i < numSamples; i++)
            s[i] = BitConverter.ToInt16(wavBytes, dataOffset + i * 2) / 32768.0;

        double[][] filters;
        switch (preset.ToLowerInvariant()) {
            case "clear":
                filters = new double[][] {
                    new double[] { 0,  120, 0.707,  0.0 },
                    new double[] { 1, 2800, 1.200,  3.5 },
                    new double[] { 1, 5000, 1.000,  2.0 },
                    new double[] { 3, 8000, 0.707,  2.5 },
                };
                break;
            case "warm":
                filters = new double[][] {
                    new double[] { 0,   80, 0.707,  0.0 },
                    new double[] { 1,  250, 0.800,  2.0 },
                    new double[] { 1, 2500, 1.000,  1.5 },
                    new double[] { 3, 8000, 0.707, -1.0 },
                };
                break;
            case "natural":
                filters = new double[][] {
                    new double[] { 0,  100, 0.707,  0.0 },
                    new double[] { 1, 3000, 1.000,  1.5 },
                    new double[] { 3, 9000, 0.707,  1.0 },
                };
                break;
            default: return;
        }

        foreach (var f in filters) {
            int    type   = (int)f[0];
            double freq   = f[1];
            double Q      = f[2];
            double gainDB = f[3];

            double w0    = 2.0 * Math.PI * freq / sampleRate;
            double cosW0 = Math.Cos(w0);
            double sinW0 = Math.Sin(w0);
            double alpha = sinW0 / (2.0 * Q);

            double b0, b1, b2, a0, a1, a2;

            switch (type) {
                case 0:
                    b0 = (1.0 + cosW0) / 2.0;
                    b1 = -(1.0 + cosW0);
                    b2 = (1.0 + cosW0) / 2.0;
                    a0 = 1.0 + alpha;
                    a1 = -2.0 * cosW0;
                    a2 = 1.0 - alpha;
                    break;
                case 1:
                    double Ap = Math.Pow(10.0, gainDB / 40.0);
                    b0 = 1.0 + alpha * Ap;
                    b1 = -2.0 * cosW0;
                    b2 = 1.0 - alpha * Ap;
                    a0 = 1.0 + alpha / Ap;
                    a1 = -2.0 * cosW0;
                    a2 = 1.0 - alpha / Ap;
                    break;
                case 2:
                    double Al  = Math.Pow(10.0, gainDB / 40.0);
                    double sqAl = Math.Sqrt(Al);
                    b0 = Al * ((Al + 1) - (Al - 1) * cosW0 + 2.0 * sqAl * alpha);
                    b1 = 2.0 * Al * ((Al - 1) - (Al + 1) * cosW0);
                    b2 = Al * ((Al + 1) - (Al - 1) * cosW0 - 2.0 * sqAl * alpha);
                    a0 = (Al + 1) + (Al - 1) * cosW0 + 2.0 * sqAl * alpha;
                    a1 = -2.0 * ((Al - 1) + (Al + 1) * cosW0);
                    a2 = (Al + 1) - (Al - 1) * cosW0 - 2.0 * sqAl * alpha;
                    break;
                case 3:
                    double Ah  = Math.Pow(10.0, gainDB / 40.0);
                    double sqAh = Math.Sqrt(Ah);
                    b0 = Ah * ((Ah + 1) + (Ah - 1) * cosW0 + 2.0 * sqAh * alpha);
                    b1 = -2.0 * Ah * ((Ah - 1) + (Ah + 1) * cosW0);
                    b2 = Ah * ((Ah + 1) - (Ah - 1) * cosW0 - 2.0 * sqAh * alpha);
                    a0 = (Ah + 1) - (Ah - 1) * cosW0 + 2.0 * sqAh * alpha;
                    a1 = 2.0 * ((Ah - 1) - (Ah + 1) * cosW0);
                    a2 = (Ah + 1) - (Ah - 1) * cosW0 - 2.0 * sqAh * alpha;
                    break;
                default: continue;
            }

            b0 /= a0; b1 /= a0; b2 /= a0;
            a1 /= a0; a2 /= a0;

            double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
            for (int i = 0; i < numSamples; i++) {
                double x0 = s[i];
                double y0 = b0*x0 + b1*x1 + b2*x2 - a1*y1 - a2*y2;
                s[i] = y0;
                x2 = x1; x1 = x0;
                y2 = y1; y1 = y0;
            }
        }

        double peak = 0.0;
        for (int i = 0; i < numSamples; i++) {
            double abs = Math.Abs(s[i]);
            if (abs > peak) peak = abs;
        }
        double scale = (peak > 0.95) ? (0.95 / peak) : 1.0;

        for (int i = 0; i < numSamples; i++) {
            double v = s[i] * scale;
            int val = (int)(v * 32767.0);
            if (val >  32767) val =  32767;
            if (val < -32768) val = -32768;
            byte[] b = BitConverter.GetBytes((short)val);
            wavBytes[dataOffset + i * 2]     = b[0];
            wavBytes[dataOffset + i * 2 + 1] = b[1];
        }
    }
}

public static class WaveOutPlayer {
    [DllImport("winmm.dll", SetLastError = true)]
    public static extern uint waveOutGetNumDevs();

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    public struct WAVEOUTCAPS {
        public ushort wMid;
        public ushort wPid;
        public uint vDriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szPname;
        public uint dwFormats;
        public ushort wChannels;
        public ushort wReserved1;
        public uint dwSupport;
    }

    [DllImport("winmm.dll", SetLastError = true, CharSet = CharSet.Auto)]
    public static extern uint waveOutGetDevCaps(IntPtr uDeviceID, ref WAVEOUTCAPS pwoc, uint cbwoc);

    [StructLayout(LayoutKind.Sequential)]
    public struct WAVEFORMATEX {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WAVEHDR {
        public IntPtr lpData;
        public uint dwBufferLength;
        public uint dwBytesRecorded;
        public IntPtr dwUser;
        public uint dwFlags;
        public uint dwLoops;
        public IntPtr lpNext;
        public IntPtr reserved;
    }

    [DllImport("winmm.dll", SetLastError = true)]
    public static extern int waveOutOpen(out IntPtr hWaveOut, IntPtr uDeviceID, ref WAVEFORMATEX lpFormat, IntPtr dwCallback, IntPtr dwInstance, uint fdwOpen);

    [DllImport("winmm.dll", SetLastError = true)]
    public static extern int waveOutPrepareHeader(IntPtr hWaveOut, ref WAVEHDR lpWaveOutHdr, uint uSize);

    [DllImport("winmm.dll", SetLastError = true)]
    public static extern int waveOutWrite(IntPtr hWaveOut, ref WAVEHDR lpWaveOutHdr, uint uSize);

    [DllImport("winmm.dll", SetLastError = true)]
    public static extern int waveOutUnprepareHeader(IntPtr hWaveOut, ref WAVEHDR lpWaveOutHdr, uint uSize);

    [DllImport("winmm.dll", SetLastError = true)]
    public static extern int waveOutClose(IntPtr hWaveOut);

    public const uint WHDR_DONE = 0x00000001;

    public static int ResolveOutputDevice() {
        // 1. Verificar configuración local speak-config.json
        string configPath = @"D:\PROYECTOS IA\TEXTOaVoz\speak-config.json";
        string preferred = null;
        if (File.Exists(configPath)) {
            try {
                string json = File.ReadAllText(configPath);
                int idx = json.IndexOf("\"OutputDevice\"", StringComparison.OrdinalIgnoreCase);
                if (idx >= 0) {
                    int colon = json.IndexOf(':', idx);
                    int q1 = json.IndexOf('\"', colon);
                    int q2 = json.IndexOf('\"', q1 + 1);
                    if (q1 >= 0 && q2 > q1) {
                        preferred = json.Substring(q1 + 1, q2 - q1 - 1).Trim();
                    }
                }
            } catch {}
        }

        // 2. Si no hay preferencia explícita o es "default", consultar el Mezclador de Windows
        if (string.IsNullOrEmpty(preferred) || preferred.Equals("default", StringComparison.OrdinalIgnoreCase)) {
            try {
                using (var baseKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Multimedia\Audio\DefaultEndpoint")) {
                    if (baseKey != null) {
                        foreach (var subName in baseKey.GetSubKeyNames()) {
                            using (var sub = baseKey.OpenSubKey(subName)) {
                                string defVal = sub.GetValue("") as string;
                                if (defVal != null && defVal.IndexOf("AntigravityF9.exe", StringComparison.OrdinalIgnoreCase) >= 0) {
                                    string ep = sub.GetValue("001_000") as string;
                                    if (!string.IsNullOrEmpty(ep)) {
                                        int gStart = ep.IndexOf('{');
                                        if (gStart >= 0) {
                                            int gEnd = ep.IndexOf('}', gStart);
                                            if (gEnd > gStart) preferred = ep.Substring(gStart, gEnd - gStart + 1);
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            } catch {}
        }

        if (string.IsNullOrEmpty(preferred) || preferred.Equals("default", StringComparison.OrdinalIgnoreCase)) {
            return -1; // WAVE_MAPPER (Predeterminado de Windows)
        }

        // 3. Buscar coincidencia en dispositivos waveOut
        uint numDevs = waveOutGetNumDevs();
        for (uint i = 0; i < numDevs; i++) {
            WAVEOUTCAPS caps = new WAVEOUTCAPS();
            waveOutGetDevCaps((IntPtr)i, ref caps, (uint)Marshal.SizeOf(caps));
            if (caps.szPname.IndexOf(preferred, StringComparison.OrdinalIgnoreCase) >= 0) {
                return (int)i;
            }
        }

        // Mapeo conocido por GUID de Windows si viene del Mezclador
        if (preferred.IndexOf("71fe7786", StringComparison.OrdinalIgnoreCase) >= 0) {
            for (uint i = 0; i < numDevs; i++) {
                WAVEOUTCAPS caps = new WAVEOUTCAPS();
                waveOutGetDevCaps((IntPtr)i, ref caps, (uint)Marshal.SizeOf(caps));
                if (caps.szPname.IndexOf("Audifonos", StringComparison.OrdinalIgnoreCase) >= 0) return (int)i;
            }
        } else if (preferred.IndexOf("ef6201a3", StringComparison.OrdinalIgnoreCase) >= 0) {
            for (uint i = 0; i < numDevs; i++) {
                WAVEOUTCAPS caps = new WAVEOUTCAPS();
                waveOutGetDevCaps((IntPtr)i, ref caps, (uint)Marshal.SizeOf(caps));
                if (caps.szPname.IndexOf("Altavoces", StringComparison.OrdinalIgnoreCase) >= 0) return (int)i;
            }
        }

        return -1;
    }

    public static string GetConfiguredEQPreset() {
        string configPath = @"D:\PROYECTOS IA\TEXTOaVoz\speak-config.json";
        if (File.Exists(configPath)) {
            try {
                string json = File.ReadAllText(configPath);
                int idx = json.IndexOf("\"EQPreset\"", StringComparison.OrdinalIgnoreCase);
                if (idx >= 0) {
                    int colon = json.IndexOf(':', idx);
                    int q1 = json.IndexOf('"', colon);
                    int q2 = json.IndexOf('"', q1 + 1);
                    if (q1 >= 0 && q2 > q1) return json.Substring(q1 + 1, q2 - q1 - 1).Trim();
                }
            } catch {}
        }
        return "clear";
    }

    public static void PlayWav(string filePath) {
        if (!File.Exists(filePath)) return;
        byte[] bytes = null;
        for (int retry = 0; retry < 5; retry++) {
            try {
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) {
                    bytes = new byte[fs.Length];
                    int totalRead = 0;
                    while (totalRead < bytes.Length) {
                        int read = fs.Read(bytes, totalRead, bytes.Length - totalRead);
                        if (read == 0) break;
                        totalRead += read;
                    }
                }
                break;
            } catch (IOException) {
                Thread.Sleep(20);
            }
        }
        if (bytes == null || bytes.Length < 44) return;

        string eqPreset = GetConfiguredEQPreset();
        if (!string.IsNullOrEmpty(eqPreset) && !eqPreset.Equals("off", StringComparison.OrdinalIgnoreCase)) {
            try {
                AgyEQ.Apply(bytes, eqPreset);
            } catch {}
        }

        ushort channels = BitConverter.ToUInt16(bytes, 22);
        uint sampleRate = BitConverter.ToUInt32(bytes, 24);
        uint byteRate = BitConverter.ToUInt32(bytes, 28);
        ushort blockAlign = BitConverter.ToUInt16(bytes, 32);
        ushort bitsPerSample = BitConverter.ToUInt16(bytes, 34);

        int dataOffset = 12;
        while (dataOffset < bytes.Length - 8) {
            string chunkId = System.Text.Encoding.ASCII.GetString(bytes, dataOffset, 4);
            int chunkSize = BitConverter.ToInt32(bytes, dataOffset + 4);
            if (chunkId == "data") {
                dataOffset += 8;
                break;
            }
            dataOffset += 8 + chunkSize;
        }

        int audioDataLen = bytes.Length - dataOffset;
        if (audioDataLen <= 0) return;
        byte[] audioData = new byte[audioDataLen];
        Buffer.BlockCopy(bytes, dataOffset, audioData, 0, audioDataLen);

        WAVEFORMATEX wfx = new WAVEFORMATEX();
        wfx.wFormatTag = 1; // PCM
        wfx.nChannels = channels;
        wfx.nSamplesPerSec = sampleRate;
        wfx.nAvgBytesPerSec = byteRate;
        wfx.nBlockAlign = blockAlign;
        wfx.wBitsPerSample = bitsPerSample;
        wfx.cbSize = 0;

        int targetDevId = ResolveOutputDevice();
        IntPtr hWaveOut;
        int res = waveOutOpen(out hWaveOut, (IntPtr)targetDevId, ref wfx, IntPtr.Zero, IntPtr.Zero, 0);
        if (res != 0) {
            res = waveOutOpen(out hWaveOut, (IntPtr)(-1), ref wfx, IntPtr.Zero, IntPtr.Zero, 0);
            if (res != 0) return;
        }

        IntPtr pData = Marshal.AllocHGlobal(audioData.Length);
        Marshal.Copy(audioData, 0, pData, audioData.Length);

        WAVEHDR hdr = new WAVEHDR();
        hdr.lpData = pData;
        hdr.dwBufferLength = (uint)audioData.Length;
        hdr.dwFlags = 0;

        waveOutPrepareHeader(hWaveOut, ref hdr, (uint)Marshal.SizeOf(hdr));
        waveOutWrite(hWaveOut, ref hdr, (uint)Marshal.SizeOf(hdr));

        while ((hdr.dwFlags & WHDR_DONE) == 0) {
            Thread.Sleep(15);
        }

        waveOutUnprepareHeader(hWaveOut, ref hdr, (uint)Marshal.SizeOf(hdr));
        Marshal.FreeHGlobal(pData);
        waveOutClose(hWaveOut);
    }

    public static void PlayChime(int deviceId = -1) {
        int sampleRate = 22050;
        int durationSamples = (int)(sampleRate * 0.45); // 450ms
        short[] samples = new short[durationSamples];

        for (int i = 0; i < durationSamples; i++) {
            double t = (double)i / sampleRate;
            double freq = (t < 0.22) ? 587.33 : 880.0; // D5 -> A5
            double envelope = 1.0 - (t / 0.45);
            samples[i] = (short)(3500 * Math.Sin(2 * Math.PI * freq * t) * envelope);
        }

        PlayRawTone(samples, sampleRate, deviceId);
    }

    public static void PlayToggleChime(bool activated, int deviceId = -1) {
        int sampleRate = 22050;
        int durationSamples = (int)(sampleRate * 0.26); // 260ms
        short[] samples = new short[durationSamples];

        // Tono ascendente para Activado (C5 523Hz -> G5 784Hz)
        // Tono descendente para Desactivado (G5 784Hz -> C5 523Hz)
        double f1 = activated ? 523.25 : 783.99;
        double f2 = activated ? 783.99 : 523.25;

        for (int i = 0; i < durationSamples; i++) {
            double t = (double)i / sampleRate;
            double freq = (t < 0.13) ? f1 : f2;
            double segT = (t < 0.13) ? t : (t - 0.13);
            double envelope = Math.Max(0.0, 1.0 - (segT / 0.13));
            samples[i] = (short)(3800 * Math.Sin(2 * Math.PI * freq * t) * envelope);
        }

        PlayRawTone(samples, sampleRate, deviceId);
    }

    public static void PlayBeepByName(string name, int deviceId = -1) {
        if (deviceId < -1) deviceId = ResolveOutputDevice();
        int sampleRate = 22050;

        if (name != null) name = name.Trim().ToLowerInvariant();

        if (name == "start" || name == "1" || name == "read") {
            // BIP 1: Pequeño bip ágil para entender que empezó a leer / procesar (880 Hz, 75ms)
            int durationSamples = (int)(sampleRate * 0.075);
            short[] samples = new short[durationSamples];
            for (int i = 0; i < durationSamples; i++) {
                double t = (double)i / sampleRate;
                double envelope = Math.Sin(Math.PI * (t / 0.075));
                samples[i] = (short)(3800 * Math.Sin(2 * Math.PI * 880.0 * t) * envelope);
            }
            PlayRawTone(samples, sampleRate, deviceId);
        }
        else if (name == "translate" || name == "2" || name == "grave" || name == "google") {
            // BIP 2: Bip más grave para entender que necesita traducción y fue enviado a Google (340 Hz, 140ms)
            int durationSamples = (int)(sampleRate * 0.140);
            short[] samples = new short[durationSamples];
            for (int i = 0; i < durationSamples; i++) {
                double t = (double)i / sampleRate;
                double envelope = Math.Sin(Math.PI * (t / 0.140));
                samples[i] = (short)(4600 * Math.Sin(2 * Math.PI * 340.0 * t) * envelope);
            }
            PlayRawTone(samples, sampleRate, deviceId);
        }
        else if (name == "ready" || name == "3" || name == "speech") {
            // BIP 3: Cuando llegue el audio y que lo empezará a leer (micro-arpegio ascendente brillante, 660 Hz -> 990 Hz, 90ms)
            int durationSamples = (int)(sampleRate * 0.090);
            short[] samples = new short[durationSamples];
            for (int i = 0; i < durationSamples; i++) {
                double t = (double)i / sampleRate;
                double freq = (t < 0.045) ? 659.25 : 987.77;
                double segT = (t < 0.045) ? (t / 0.045) : ((t - 0.045) / 0.045);
                double envelope = Math.Sin(Math.PI * Math.Max(0.0, Math.Min(1.0, segT)));
                samples[i] = (short)(3800 * Math.Sin(2 * Math.PI * freq * t) * envelope);
            }
            PlayRawTone(samples, sampleRate, deviceId);
        }
        else if (name == "finish" || name == "end" || name == "done" || name == "4") {
            // BIP 4: Fin de lectura / locución completada (cadencia descendente suave, 784 Hz -> 523 Hz, 110ms)
            int durationSamples = (int)(sampleRate * 0.110);
            short[] samples = new short[durationSamples];
            for (int i = 0; i < durationSamples; i++) {
                double t = (double)i / sampleRate;
                double freq = (t < 0.055) ? 783.99 : 523.25;
                double segT = (t < 0.055) ? (t / 0.055) : ((t - 0.055) / 0.055);
                double envelope = Math.Sin(Math.PI * Math.Max(0.0, Math.Min(1.0, segT)));
                samples[i] = (short)(3600 * Math.Sin(2 * Math.PI * freq * t) * envelope);
            }
            PlayRawTone(samples, sampleRate, deviceId);
        }
    }

    private static void PlayRawTone(short[] samples, int sampleRate, int deviceId) {
        WAVEFORMATEX wfx = new WAVEFORMATEX();
        wfx.wFormatTag = 1;
        wfx.nChannels = 1;
        wfx.nSamplesPerSec = (uint)sampleRate;
        wfx.nAvgBytesPerSec = (uint)(sampleRate * 2);
        wfx.nBlockAlign = 2;
        wfx.wBitsPerSample = 16;
        wfx.cbSize = 0;

        IntPtr hWaveOut;
        int res = waveOutOpen(out hWaveOut, (IntPtr)deviceId, ref wfx, IntPtr.Zero, IntPtr.Zero, 0);
        if (res != 0) {
            res = waveOutOpen(out hWaveOut, (IntPtr)(-1), ref wfx, IntPtr.Zero, IntPtr.Zero, 0);
            if (res != 0) return;
        }

        int byteLen = samples.Length * 2;
        IntPtr pData = Marshal.AllocHGlobal(byteLen);
        byte[] raw = new byte[byteLen];
        Buffer.BlockCopy(samples, 0, raw, 0, byteLen);
        Marshal.Copy(raw, 0, pData, byteLen);

        WAVEHDR hdr = new WAVEHDR();
        hdr.lpData = pData;
        hdr.dwBufferLength = (uint)byteLen;
        hdr.dwFlags = 0;

        waveOutPrepareHeader(hWaveOut, ref hdr, (uint)Marshal.SizeOf(hdr));
        waveOutWrite(hWaveOut, ref hdr, (uint)Marshal.SizeOf(hdr));

        while ((hdr.dwFlags & WHDR_DONE) == 0) {
            Thread.Sleep(15);
        }

        waveOutUnprepareHeader(hWaveOut, ref hdr, (uint)Marshal.SizeOf(hdr));
        Marshal.FreeHGlobal(pData);
        waveOutClose(hWaveOut);
    }
}

// ==============================================================================
// SERVICIO RESIDENTE: System Tray, Hotkeys (F9/F8) y Detección de Doble F9
// ==============================================================================
public class AntigravityHotkeyService : Form {
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    public static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    public static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, ref COPYDATASTRUCT lParam);

    public const int MOD_NOREPEAT = 0x4000;
    public const int WM_HOTKEY = 0x0312;
    public const uint WM_COPYDATA = 0x004A;

    [StructLayout(LayoutKind.Sequential)]
    public struct COPYDATASTRUCT {
        public IntPtr dwData;
        public int cbData;
        public IntPtr lpData;
    }

    public const int HOTKEY_ID_F9 = 9001; // F9: Leer respuesta Antigravity / Doble F9: Toggle Autolectura
    public const int HOTKEY_ID_F8 = 9002; // F8: Leer texto seleccionado en Windows

    public const uint VK_F9 = 0x78;
    public const uint VK_F8 = 0x77;

    public const byte VK_CONTROL = 0x11;
    public const byte VK_C = 0x43;
    public const uint KEYEVENTF_KEYUP = 0x0002;

    [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll", SetLastError = true)] public static extern bool OpenClipboard(IntPtr hWndNewOwner);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool CloseClipboard();
    [DllImport("user32.dll")] public static extern IntPtr GetClipboardData(uint uFormat);
    [DllImport("user32.dll")] public static extern bool IsClipboardFormatAvailable(uint uFormat);
    [DllImport("kernel32.dll")] public static extern IntPtr GlobalLock(IntPtr hMem);
    [DllImport("kernel32.dll")] public static extern bool GlobalUnlock(IntPtr hMem);

    public const uint CF_UNICODETEXT = 13;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern IntPtr OpenFileMapping(uint dwDesiredAccess, bool bInheritHandle, string lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    private const uint FILE_MAP_READ = 0x0004;

    private NotifyIcon _trayIcon;
    private Process _activeSpeechProc = null;
    private string _logPath = @"D:\PROYECTOS IA\TEXTOaVoz\f9-hotkey.log";
    private MenuItem _deviceSubmenu;
    private MenuItem _engineSubmenu;
    private MenuItem _autoSpeakMenuItem;
    private MenuItem _announceMenuItem;
    private MenuItem _autoTranslateMenuItem;
    private MenuItem _translateEngineSubmenu;
    private string _translateEngine = "google";
    private bool _announceOnAutoEnabled = true;
    private bool _autoTranslateEnabled = true;

    // Monitoreo en caliente de MEMORIAx v3.0
    private System.Windows.Forms.Timer _memoriaxCheckTimer;
    private bool _memoriaxWasConnected = false;
    private bool _memoriaxFirstCheck = true;
    private MenuItem _memoriaxMenuItem;

    // Iconos de estado (Azul marino = Manual / Verde = Autolectura Activa / Rojo = Error Groq)
    private Icon _iconManual;
    private Icon _iconAuto;
    private Icon _iconError;
    private bool _autoSpeakEnabled = false;

    // Estado de Alerta/Parpadeo para errores de Grok (xAI)
    private bool _grokErrorActive = false;
    private string _grokErrorReason = "";
    private System.Windows.Forms.Timer _grokBlinkTimer;
    private int _blinkTick = 0;
    private MenuItem _grokErrorMenuItem;
    private MenuItem _grokEditConfigMenuItem;
    private MenuItem _grokPortalMenuItem;

    // Temporizador para diferenciar Pulsación Simple vs Doble Pulsación de F9
    private System.Windows.Forms.Timer _f9Timer;
    private bool _f9StoppedSpeech = false;
    private FileSystemWatcher _configWatcher;

    // Watchers autónomos de Transcripts para Autolectura sin depender de hooks
    private readonly object _speechLock = new object();
    private List<FileSystemWatcher> _transcriptWatchers = new List<FileSystemWatcher>();
    private readonly object _watcherLock = new object();
    private readonly Dictionary<string, System.Threading.Timer> _debounceTimers = new Dictionary<string, System.Threading.Timer>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _lastSpokenSteps = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    private DateTime _serviceStartTime = DateTime.UtcNow;

    // Cola FIFO de autolectura para proyectos/chats que terminan mientras otro se está leyendo
    private readonly object _queueLock = new object();
    private readonly Queue<string> _autoReadQueue = new Queue<string>();
    private readonly HashSet<string> _autoReadQueuedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly AutoResetEvent _queueSignal = new AutoResetEvent(false);
    private Thread _queueWorkerThread = null;
    private volatile bool _isShuttingDown = false;
    private const int MAX_AUTO_READ_QUEUE = 20;

    private void Log(string msg) {
        try {
            File.AppendAllText(_logPath, "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "] " + msg + Environment.NewLine);
        } catch {}
    }

    public AntigravityHotkeyService() {
        try {
            Log("=== AntigravityHotkeyService Constructor Iniciado ===");
            this.Text = "AntigravityF9_ResidentService";
            this.ShowInTaskbar = false;
            this.WindowState = FormWindowState.Minimized;
            this.FormBorderStyle = FormBorderStyle.FixedToolWindow;
            this.Opacity = 0;
            this.Width = 0;
            this.Height = 0;

            _trayIcon = new NotifyIcon();

            // 1. Cargar iconos de estados
            string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
            string icoManualPath = Path.Combine(exeDir, "speaker.ico");
            string icoAutoPath = Path.Combine(exeDir, "speaker_auto.ico");
            string icoErrorPath = Path.Combine(exeDir, "speaker_error.ico");

            try {
                if (File.Exists(icoManualPath)) _iconManual = new Icon(icoManualPath);
                else _iconManual = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            } catch {
                _iconManual = SystemIcons.Application;
            }

            try {
                if (File.Exists(icoAutoPath)) _iconAuto = new Icon(icoAutoPath);
                else _iconAuto = _iconManual;
            } catch {
                _iconAuto = _iconManual;
            }

            try {
                if (File.Exists(icoErrorPath)) _iconError = new Icon(icoErrorPath);
                else _iconError = _iconManual;
            } catch {
                _iconError = _iconManual;
            }

            _trayIcon.Visible = true;
            Log("Checkpoint: Iconos listos, iniciando IPC...");
            StartIpcPipeServer();

            string curEngine = GetConfiguredTranslateEngine();
            if (curEngine == "local" || curEngine == "marian") {
                EnsureLocalTranslateServerRunning();
            }

            // 2. Temporizador para detección de doble pulsación F9 (280 ms de umbral ágil)
            _f9Timer = new System.Windows.Forms.Timer();
            _f9Timer.Interval = 280;
            _f9Timer.Tick += (s, e) => {
                _f9Timer.Stop();
                bool wasStopping = _f9StoppedSpeech;
                _f9StoppedSpeech = false;
                if (wasStopping) {
                    Log("Pulsación simple de F9 confirmada (Detención de locución completada).");
                } else {
                    Log("Pulsación simple de F9 confirmada -> Iniciando lectura de chat.");
                    TriggerReadAntigravity();
                }
            };

            // 2B. Temporizador para parpadeo periódico de alerta en Grok (xAI) (cada 4s dos destellos nítidos)
            _grokBlinkTimer = new System.Windows.Forms.Timer();
            _grokBlinkTimer.Interval = 500;
            _grokBlinkTimer.Tick += (s, e) => {
                if (!_grokErrorActive) {
                    _grokBlinkTimer.Stop();
                    _trayIcon.Icon = (_autoSpeakEnabled ? _iconAuto : _iconManual);
                    return;
                }
                _blinkTick++;
                if (_blinkTick == 0 || _blinkTick == 2) {
                    _trayIcon.Icon = _iconError ?? _iconManual;
                } else {
                    _trayIcon.Icon = (_autoSpeakEnabled ? _iconAuto : _iconManual);
                }
                if (_blinkTick >= 7) {
                    _blinkTick = -1;
                }
            };

            // 3. Iniciar sesión de audio WASAPI permanente en Mezclador de Windows
            Log("Checkpoint: Iniciando AudioSession...");
            AudioSessionHolder.StartSession("Antigravity Voz", icoManualPath);

            // 4. Menú contextual
            Log("Checkpoint: Construyendo ContextMenu...");
            ContextMenu menu = new ContextMenu();
            menu.MenuItems.Add(new MenuItem("Leer chat activo de Antigravity (F9)", (s, e) => TriggerReadAntigravity()));
            menu.MenuItems.Add(new MenuItem("Leer texto seleccionado en Windows (F8)", (s, e) => TriggerReadSelection()));
            menu.MenuItems.Add(new MenuItem("Detener lectura actual", (s, e) => StopCurrentSpeech()));
            menu.MenuItems.Add("-");

            // Elemento interactivo de Autolectura
            _autoSpeakMenuItem = new MenuItem("Autolectura al terminar turno (Doble F9)", (s, e) => ToggleAutoSpeak());
            menu.MenuItems.Add(_autoSpeakMenuItem);

            _announceMenuItem = new MenuItem("Anunciar Proyecto y Chat al leer", (s, e) => ToggleAnnounceContext());
            menu.MenuItems.Add(_announceMenuItem);

            _autoTranslateMenuItem = new MenuItem("Traducción automática a español (F8/F9)", (s, e) => ToggleAutoTranslate());
            menu.MenuItems.Add(_autoTranslateMenuItem);

            _translateEngineSubmenu = new MenuItem("  Motor de traducción activo");
            BuildTranslateEngineSubmenu(_translateEngineSubmenu);
            menu.MenuItems.Add(_translateEngineSubmenu);
            menu.MenuItems.Add("-");

            // Elemento de advertencia cuando Grok (xAI) tiene error
            _grokErrorMenuItem = new MenuItem("⚠️ Alerta Grok (xAI): Ver detalle del error...", (s, e) => {
                var dr = MessageBox.Show(
                    "Grok (xAI) TTS reporta un error o falta de configuración:\n\n" +
                    (!string.IsNullOrEmpty(_grokErrorReason) ? _grokErrorReason : "Falta GrokApiKey en speak-config.json") +
                    "\n\n• ¿Deseas abrir 'speak-config.json' en el Bloc de Notas ahora para pegar tu API Key?\n" +
                    "• (Haz clic en 'No' si deseas ir a console.x.ai en el navegador para copiar tu clave).",
                    "Configurar API Key de Grok (xAI)",
                    MessageBoxButtons.YesNoCancel,
                    MessageBoxIcon.Information
                );
                if (dr == DialogResult.Yes) {
                    try { Process.Start("notepad.exe", @"D:\PROYECTOS IA\TEXTOaVoz\speak-config.json"); } catch {}
                } else if (dr == DialogResult.No) {
                    try {
                        Process.Start(new ProcessStartInfo {
                            FileName = "https://console.x.ai/api-keys",
                            UseShellExecute = true
                        });
                    } catch {}
                }
            });
            _grokErrorMenuItem.Visible = false;
            menu.MenuItems.Add(_grokErrorMenuItem);

            // Acceso 1: Ir directo a la modificación del .json para cargar la apikey
            _grokEditConfigMenuItem = new MenuItem("  📝 Abrir speak-config.json para pegar API Key...", (s, e) => {
                try {
                    Process.Start("notepad.exe", @"D:\PROYECTOS IA\TEXTOaVoz\speak-config.json");
                } catch {}
            });
            _grokEditConfigMenuItem.Visible = false;
            menu.MenuItems.Add(_grokEditConfigMenuItem);

            // Acceso 2: Ir a buscar la apikey a la web
            _grokPortalMenuItem = new MenuItem("  🌐 Obtener API Key en console.x.ai (Navegador)...", (s, e) => {
                try {
                    Process.Start(new ProcessStartInfo {
                        FileName = "https://console.x.ai/api-keys",
                        UseShellExecute = true
                    });
                } catch {}
            });
            _grokPortalMenuItem.Visible = false;
            menu.MenuItems.Add(_grokPortalMenuItem);

            // Submenú de selección de motor de voz
            Log("Checkpoint: Construyendo EngineSubmenu...");
            _engineSubmenu = new MenuItem("Motor de voz");
            BuildEngineSubmenu(_engineSubmenu);
            menu.MenuItems.Add(_engineSubmenu);

            // Submenú de selección de dispositivo de audio
            Log("Checkpoint: Construyendo DeviceSubmenu...");
            _deviceSubmenu = new MenuItem("Dispositivo de salida de audio");
            BuildDeviceSubmenu(_deviceSubmenu);
            menu.MenuItems.Add(_deviceSubmenu);

            menu.MenuItems.Add(new MenuItem("Abrir Mezclador de volumen de Windows...", (s, e) => {
                try { Process.Start("ms-settings:apps-volume"); }
                catch { try { Process.Start("sndvol.exe"); } catch {} }
            }));

            menu.MenuItems.Add(new MenuItem("Probar sonido / Activar en Mezclador", (s, e) => {
                ThreadPool.QueueUserWorkItem(_ => {
                    int devId = WaveOutPlayer.ResolveOutputDevice();
                    WaveOutPlayer.PlayChime(devId);
                });
            }));

            menu.MenuItems.Add("-");
            _memoriaxMenuItem = new MenuItem("MEMORIAx: Detectando...", (s, e) => {
                int pid;
                bool alive = CheckMemoriaXAlive(out pid);
                ShowMemoriaXNotification(
                    alive ? "⚡ MEMORIAx v3.0 Activo" : "⚠️ MEMORIAx Inactivo",
                    alive ? string.Format("Operando vía Zero-Copy SHM (PID: {0}).", pid) : "Modo Fallback a disco activo."
                );
            });
            menu.MenuItems.Add(_memoriaxMenuItem);

            menu.MenuItems.Add(new MenuItem("Iniciar MEMORIAx...", (s, e) => {
                try {
                    string launcher = @"D:\PROYECTOS IA\MEMORIAx\INICIAR_MEMORIAx.bat";
                    if (File.Exists(launcher)) Process.Start(launcher);
                } catch (Exception ex) {
                    Log("Error iniciando MEMORIAx: " + ex.Message);
                }
            }));

            menu.MenuItems.Add("-");
            menu.MenuItems.Add(new MenuItem("Salir", (s, e) => {
                Log("Saliendo por menú de usuario.");
                _trayIcon.Visible = false;
                Application.Exit();
            }));
            _trayIcon.ContextMenu = menu;

            // 5. Cargar estado inicial de AutoSpeak y actualizar icono
            Log("Checkpoint: LoadAutoSpeakConfig...");
            LoadAutoSpeakConfig();

            // 6. Observador de cambios en tiempo real para speak-config.json
            try {
                _configWatcher = new FileSystemWatcher(exeDir, "speak-config.json");
                _configWatcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size;
                _configWatcher.Changed += (s, e) => {
                    Thread.Sleep(80); // Debounce de escritura en disco
                    try {
                        if (this.IsHandleCreated) {
                            this.BeginInvoke((MethodInvoker)(() => LoadAutoSpeakConfig()));
                        }
                    } catch {}
                };
                _configWatcher.EnableRaisingEvents = true;
            } catch {}

            // 7. Cola FIFO de autolectura + Observadores autónomos de transcripts de Antigravity
            Log("Checkpoint: StartAutoReadQueueWorker & SetupTranscriptWatchers...");
            StartAutoReadQueueWorker();
            SetupTranscriptWatchers();

            // 8. Monitor en caliente de MEMORIAx v3.0 (Zero-Copy SHM / Proceso)
            _memoriaxCheckTimer = new System.Windows.Forms.Timer();
            _memoriaxCheckTimer.Interval = 1500;
            _memoriaxCheckTimer.Tick += OnMemoriaXTimerTick;
            _memoriaxCheckTimer.Start();
            Log("=== Constructor Finalizado Exitosamente ===");
        } catch (Exception ex) {
            Log("ERROR FATAL EN CONSTRUCTOR: " + ex.ToString());
        }
    }

    private void LoadAutoSpeakConfig() {
        string configPath = @"D:\PROYECTOS IA\TEXTOaVoz\speak-config.json";
        if (File.Exists(configPath)) {
            try {
                string json = File.ReadAllText(configPath);
                int idx = json.IndexOf("\"AutoSpeak\"", StringComparison.OrdinalIgnoreCase);
                if (idx >= 0) {
                    int colon = json.IndexOf(':', idx);
                    string rest = json.Substring(colon + 1).TrimStart();
                    _autoSpeakEnabled = rest.StartsWith("true", StringComparison.OrdinalIgnoreCase);
                    if (!_autoSpeakEnabled) {
                        ClearAutoReadQueue("AutoSpeak desactivado desde configuración");
                    }
                }
                int idxAnnounce = json.IndexOf("\"AnnounceOnAuto\"", StringComparison.OrdinalIgnoreCase);
                if (idxAnnounce >= 0) {
                    int colon = json.IndexOf(':', idxAnnounce);
                    string rest = json.Substring(colon + 1).TrimStart();
                    _announceOnAutoEnabled = !rest.StartsWith("false", StringComparison.OrdinalIgnoreCase);
                }
                int idxTranslate = json.IndexOf("\"AutoTranslate\"", StringComparison.OrdinalIgnoreCase);
                if (idxTranslate >= 0) {
                    int colon = json.IndexOf(':', idxTranslate);
                    string rest = json.Substring(colon + 1).TrimStart();
                    _autoTranslateEnabled = !rest.StartsWith("false", StringComparison.OrdinalIgnoreCase);
                }
                int idxEngine = json.IndexOf("\"TranslateEngine\"", StringComparison.OrdinalIgnoreCase);
                if (idxEngine >= 0) {
                    int colon = json.IndexOf(':', idxEngine);
                    int q1 = json.IndexOf('"', colon);
                    int q2 = json.IndexOf('"', q1 + 1);
                    if (q1 >= 0 && q2 > q1) _translateEngine = json.Substring(q1 + 1, q2 - q1 - 1).Trim().ToLowerInvariant();
                }
            } catch {}
        }
        UpdateTrayIconAndMenu();
    }

    private string GetConfiguredTranslateEngine() {
        string configPath = @"D:\PROYECTOS IA\TEXTOaVoz\speak-config.json";
        if (File.Exists(configPath)) {
            try {
                string json = File.ReadAllText(configPath);
                int idx = json.IndexOf("\"TranslateEngine\"", StringComparison.OrdinalIgnoreCase);
                if (idx >= 0) {
                    int colon = json.IndexOf(':', idx);
                    int q1 = json.IndexOf('"', colon);
                    int q2 = json.IndexOf('"', q1 + 1);
                    if (q1 >= 0 && q2 > q1) return json.Substring(q1 + 1, q2 - q1 - 1).Trim().ToLowerInvariant();
                }
            } catch {}
        }
        return "google";
    }

    private void SetTranslateEngine(string engine) {
        _translateEngine = engine.ToLowerInvariant();
        try {
            string configPath = @"D:\PROYECTOS IA\TEXTOaVoz\speak-config.json";
            if (File.Exists(configPath)) {
                string json = File.ReadAllText(configPath);
                if (json.IndexOf("\"TranslateEngine\"", StringComparison.OrdinalIgnoreCase) >= 0) {
                    json = System.Text.RegularExpressions.Regex.Replace(
                        json,
                        "(\"TranslateEngine\"\\s*:\\s*\")[^\"]*(\")",
                        "${1}" + _translateEngine + "${2}",
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase
                    );
                } else {
                    int lastBrace = json.LastIndexOf('}');
                    if (lastBrace > 0) {
                        string insert = ",\n  \"TranslateEngine\": \"" + _translateEngine + "\"\n}";
                        json = json.Substring(0, lastBrace) + insert;
                    }
                }
                File.WriteAllText(configPath, json, System.Text.Encoding.UTF8);
                Log("TranslateEngine actualizado en config a: " + _translateEngine);
            }
        } catch (Exception ex) {
            Log("ERROR guardando TranslateEngine en config: " + ex.Message);
        }
        if (_translateEngineSubmenu != null) {
            BuildTranslateEngineSubmenu(_translateEngineSubmenu);
        }
        if (_translateEngine == "local" || _translateEngine == "marian") {
            EnsureLocalTranslateServerRunning();
        }
        try {
            if (_trayIcon != null) {
                string label = "Google Translate (Ultra-rápido ~20ms)";
                if (_translateEngine == "groq") label = "Groq Cloud (LPU Ultra-rápido ~900ms)";
                else if (_translateEngine == "local" || _translateEngine == "marian") label = "Modelo Local MarianMT (Offline ~500ms)";
                else if (_translateEngine == "model" || _translateEngine == "gemini") label = "Modelo de IA (Gemini Flash)";
                _trayIcon.ShowBalloonTip(1800, "Motor de Traducción", "Motor activo: " + label, ToolTipIcon.Info);
            }
        } catch {}
    }

    private void BuildTranslateEngineSubmenu(MenuItem parent) {
        parent.MenuItems.Clear();
        string current = GetConfiguredTranslateEngine();

        MenuItem googleItem = new MenuItem("Google Translate (Ultra-rápido ~20ms)", (s, e) => SetTranslateEngine("google"));
        MenuItem groqItem = new MenuItem("Groq Cloud (LPU Ultra-rápido ~900ms)", (s, e) => SetTranslateEngine("groq"));
        MenuItem localItem = new MenuItem("Modelo Local MarianMT (Offline ~500ms)", (s, e) => SetTranslateEngine("local"));
        MenuItem modelItem = new MenuItem("Modelo de IA (Gemini Flash)", (s, e) => SetTranslateEngine("model"));

        if (current.Equals("groq", StringComparison.OrdinalIgnoreCase)) {
            groqItem.Checked = true;
        } else if (current.Equals("local", StringComparison.OrdinalIgnoreCase) || current.Equals("marian", StringComparison.OrdinalIgnoreCase)) {
            localItem.Checked = true;
        } else if (current.Equals("model", StringComparison.OrdinalIgnoreCase) || current.Equals("gemini", StringComparison.OrdinalIgnoreCase)) {
            modelItem.Checked = true;
        } else {
            googleItem.Checked = true;
        }

        parent.MenuItems.Add(googleItem);
        parent.MenuItems.Add(groqItem);
        parent.MenuItems.Add(localItem);
        parent.MenuItems.Add(modelItem);
    }

    private static void EnsureLocalTranslateServerRunning() {
        ThreadPool.QueueUserWorkItem(_ => {
            try {
                using (var tcp = new System.Net.Sockets.TcpClient()) {
                    var iar = tcp.BeginConnect("127.0.0.1", 58291, null, null);
                    if (iar.AsyncWaitHandle.WaitOne(150, false)) {
                        tcp.EndConnect(iar);
                        return;
                    }
                }
            } catch {}

            try {
                string pyScript = @"D:\PROYECTOS IA\TEXTOaVoz\local_translate.py";
                if (File.Exists(pyScript)) {
                    ProcessStartInfo psi = new ProcessStartInfo {
                        FileName = "python.exe",
                        Arguments = "\"" + pyScript + "\" --serve",
                        CreateNoWindow = true,
                        UseShellExecute = false,
                        WindowStyle = ProcessWindowStyle.Hidden
                    };
                    Process.Start(psi);
                }
            } catch {}
        });
    }

    public void ToggleAutoTranslate() {
        _autoTranslateEnabled = !_autoTranslateEnabled;
        try {
            string configPath = @"D:\PROYECTOS IA\TEXTOaVoz\speak-config.json";
            if (File.Exists(configPath)) {
                string json = File.ReadAllText(configPath);
                if (json.IndexOf("\"AutoTranslate\"", StringComparison.OrdinalIgnoreCase) >= 0) {
                    json = System.Text.RegularExpressions.Regex.Replace(
                        json,
                        "(\"AutoTranslate\"\\s*:\\s*)(true|false)",
                        "${1}" + (_autoTranslateEnabled ? "true" : "false"),
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase
                    );
                } else {
                    int lastBrace = json.LastIndexOf('}');
                    if (lastBrace > 0) {
                        string insert = ",\n  \"AutoTranslate\": " + (_autoTranslateEnabled ? "true" : "false") + "\n}";
                        json = json.Substring(0, lastBrace) + insert;
                    }
                }
                File.WriteAllText(configPath, json, System.Text.Encoding.UTF8);
                Log("AutoTranslate actualizado a: " + _autoTranslateEnabled);
            }
        } catch (Exception ex) {
            Log("ERROR guardando AutoTranslate en config: " + ex.Message);
        }
        UpdateTrayIconAndMenu();
        try {
            if (_trayIcon != null) {
                _trayIcon.ShowBalloonTip(1500, "Traductor de Voz Antigravity",
                    _autoTranslateEnabled ? "Traducción automática a español: ACTIVADA" : "Traducción automática a español: DESACTIVADA",
                    ToolTipIcon.Info);
            }
        } catch {}
    }

    public void ToggleAnnounceContext() {
        _announceOnAutoEnabled = !_announceOnAutoEnabled;
        try {
            string configPath = @"D:\PROYECTOS IA\TEXTOaVoz\speak-config.json";
            if (File.Exists(configPath)) {
                string json = File.ReadAllText(configPath);
                if (json.IndexOf("\"AnnounceOnAuto\"", StringComparison.OrdinalIgnoreCase) >= 0) {
                    json = System.Text.RegularExpressions.Regex.Replace(
                        json,
                        "(\"AnnounceOnAuto\"\\s*:\\s*)(true|false)",
                        "${1}" + (_announceOnAutoEnabled ? "true" : "false"),
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase
                    );
                } else {
                    int lastBrace = json.LastIndexOf('}');
                    if (lastBrace > 0) {
                        string insert = ",\n  \"AnnounceOnAuto\": " + (_announceOnAutoEnabled ? "true" : "false") + "\n}";
                        json = json.Substring(0, lastBrace) + insert;
                    }
                }
                if (json.IndexOf("\"AnnounceOnManual\"", StringComparison.OrdinalIgnoreCase) >= 0) {
                    json = System.Text.RegularExpressions.Regex.Replace(
                        json,
                        "(\"AnnounceOnManual\"\\s*:\\s*)(true|false)",
                        "${1}" + (_announceOnAutoEnabled ? "true" : "false"),
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase
                    );
                } else {
                    int lastBrace = json.LastIndexOf('}');
                    if (lastBrace > 0) {
                        string insert = ",\n  \"AnnounceOnManual\": " + (_announceOnAutoEnabled ? "true" : "false") + "\n}";
                        json = json.Substring(0, lastBrace) + insert;
                    }
                }
                File.WriteAllText(configPath, json, System.Text.Encoding.UTF8);
                Log("AnnounceContext actualizado a: " + _announceOnAutoEnabled);
            }
        } catch (Exception ex) {
            Log("ERROR guardando AnnounceContext en config: " + ex.Message);
        }
        UpdateTrayIconAndMenu();
    }

    public void ToggleAutoSpeak() {
        SetAutoSpeak(!_autoSpeakEnabled);
    }

    public void SetAutoSpeak(bool enable) {
        _autoSpeakEnabled = enable;
        if (!_autoSpeakEnabled) {
            StopCurrentSpeech();
        }
        try {
            string configPath = @"D:\PROYECTOS IA\TEXTOaVoz\speak-config.json";
            if (File.Exists(configPath)) {
                string json = File.ReadAllText(configPath);
                if (json.IndexOf("\"AutoSpeak\"", StringComparison.OrdinalIgnoreCase) >= 0) {
                    json = System.Text.RegularExpressions.Regex.Replace(
                        json,
                        "(\"AutoSpeak\"\\s*:\\s*)(true|false)",
                        "${1}" + (_autoSpeakEnabled ? "true" : "false"),
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase
                    );
                } else {
                    int lastBrace = json.LastIndexOf('}');
                    if (lastBrace > 0) {
                        string insert = ",\n  \"AutoSpeak\": " + (_autoSpeakEnabled ? "true" : "false") + "\n}";
                        json = json.Substring(0, lastBrace) + insert;
                    }
                }
                File.WriteAllText(configPath, json, System.Text.Encoding.UTF8);
                Log("AutoSpeak actualizado a: " + _autoSpeakEnabled);
            }
        } catch (Exception ex) {
            Log("ERROR guardando AutoSpeak en config: " + ex.Message);
        }

        UpdateTrayIconAndMenu();

        // Chime armónico de confirmación (Ascendente = ON, Descendente = OFF)
        ThreadPool.QueueUserWorkItem(_ => {
            int devId = WaveOutPlayer.ResolveOutputDevice();
            WaveOutPlayer.PlayToggleChime(_autoSpeakEnabled, devId);
        });
    }

    public void SetGrokErrorState(bool hasError, string reason) {
        _grokErrorActive = hasError;
        _grokErrorReason = reason ?? "";
        if (hasError) {
            _blinkTick = 0;
            if (!_grokBlinkTimer.Enabled) _grokBlinkTimer.Start();
            if (_grokErrorMenuItem != null) {
                _grokErrorMenuItem.Visible = true;
                string label = string.IsNullOrEmpty(reason) ? "⚠️ Alerta Grok: Ver detalle" : ("⚠️ Grok: " + reason);
                if (label.Length > 50) label = label.Substring(0, 47) + "...";
                _grokErrorMenuItem.Text = label;
            }
            if (_grokEditConfigMenuItem != null) {
                _grokEditConfigMenuItem.Visible = true;
            }
            if (_grokPortalMenuItem != null) {
                _grokPortalMenuItem.Visible = true;
            }
            Log("SetGrokErrorState: ERROR ACTIVO (" + _grokErrorReason + ")");
        } else {
            _grokBlinkTimer.Stop();
            if (_grokErrorMenuItem != null) {
                _grokErrorMenuItem.Visible = false;
            }
            if (_grokEditConfigMenuItem != null) {
                _grokEditConfigMenuItem.Visible = false;
            }
            if (_grokPortalMenuItem != null) {
                _grokPortalMenuItem.Visible = false;
            }
            _trayIcon.Icon = (_autoSpeakEnabled ? _iconAuto : _iconManual);
            Log("SetGrokErrorState: ERROR DESACTIVADO (OK)");
        }
        UpdateTrayIconAndMenu();
    }

    private string GetConfiguredGrokKey() {
        string configPath = @"D:\PROYECTOS IA\TEXTOaVoz\speak-config.json";
        if (File.Exists(configPath)) {
            try {
                string json = File.ReadAllText(configPath);
                int idxKey = json.IndexOf("\"GrokApiKey\"", StringComparison.OrdinalIgnoreCase);
                if (idxKey < 0) idxKey = json.IndexOf("\"XaiApiKey\"", StringComparison.OrdinalIgnoreCase);
                if (idxKey >= 0) {
                    int colon = json.IndexOf(':', idxKey);
                    int q1 = json.IndexOf('\"', colon);
                    int q2 = json.IndexOf('\"', q1 + 1);
                    if (q1 >= 0 && q2 > q1) {
                        string k = json.Substring(q1 + 1, q2 - q1 - 1).Trim();
                        return System.Text.RegularExpressions.Regex.Replace(k, @"^(xai\s*:\s*|xai\s+|grok\s*:\s*|grok\s+)", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
                    }
                }
            } catch {}
        }
        string envKey = Environment.GetEnvironmentVariable("XAI_API_KEY") ?? Environment.GetEnvironmentVariable("GROK_API_KEY") ?? "";
        return System.Text.RegularExpressions.Regex.Replace(envKey, @"^(xai\s*:\s*|xai\s+|grok\s*:\s*|grok\s+)", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
    }

    private void UpdateTrayIconAndMenu() {
        string currentEng = GetConfiguredEngine();
        if (currentEng.Equals("grok", StringComparison.OrdinalIgnoreCase) || currentEng.Equals("xai", StringComparison.OrdinalIgnoreCase)) {
            string key = GetConfiguredGrokKey();
            if (string.IsNullOrEmpty(key)) {
                _grokErrorActive = true;
                _grokErrorReason = "Falta GrokApiKey en speak-config.json";
                if (!_grokBlinkTimer.Enabled) _grokBlinkTimer.Start();
                if (_grokErrorMenuItem != null) {
                    _grokErrorMenuItem.Visible = true;
                    _grokErrorMenuItem.Text = "⚠️ Grok: Falta GrokApiKey en config";
                }
                if (_grokEditConfigMenuItem != null) {
                    _grokEditConfigMenuItem.Visible = true;
                }
                if (_grokPortalMenuItem != null) {
                    _grokPortalMenuItem.Visible = true;
                }
            }
        } else {
            // Si el motor actual NO es grok, apagar parpadeo y ocultar menú de error grok
            if (_grokErrorActive) {
                _grokErrorActive = false;
                _grokBlinkTimer.Stop();
                if (_grokErrorMenuItem != null) _grokErrorMenuItem.Visible = false;
                if (_grokEditConfigMenuItem != null) _grokEditConfigMenuItem.Visible = false;
                if (_grokPortalMenuItem != null) _grokPortalMenuItem.Visible = false;
            }
        }

        if (!_grokErrorActive) {
            if (_autoSpeakEnabled && _iconAuto != null) {
                _trayIcon.Icon = _iconAuto;
                _trayIcon.Text = "Antigravity Voz [AUTO ON] (F9: Leer | 2xF9: Off)";
            } else if (_iconManual != null) {
                _trayIcon.Icon = _iconManual;
                _trayIcon.Text = "Antigravity Voz [Manual] (F9: Leer | 2xF9: Auto)";
            }
        } else {
            string t = "Antigravity Voz [ALERTA GROK] " + (_autoSpeakEnabled ? "(Auto ON)" : "(Manual)");
            if (t.Length > 63) t = t.Substring(0, 63);
            _trayIcon.Text = t;
        }

        if (_autoSpeakMenuItem != null) {
            _autoSpeakMenuItem.Checked = _autoSpeakEnabled;
        }

        if (_announceMenuItem != null) {
            _announceMenuItem.Checked = _announceOnAutoEnabled;
        }

        if (_autoTranslateMenuItem != null) {
            _autoTranslateMenuItem.Checked = _autoTranslateEnabled;
        }

        if (_translateEngineSubmenu != null) {
            _translateEngineSubmenu.Enabled = _autoTranslateEnabled;
            BuildTranslateEngineSubmenu(_translateEngineSubmenu);
        }

        if (_engineSubmenu != null) {
            BuildEngineSubmenu(_engineSubmenu);
        }
    }

    private string GetConfiguredOutputDevice() {
        string configPath = @"D:\PROYECTOS IA\TEXTOaVoz\speak-config.json";
        if (File.Exists(configPath)) {
            try {
                string json = File.ReadAllText(configPath);
                int idx = json.IndexOf("\"OutputDevice\"", StringComparison.OrdinalIgnoreCase);
                if (idx >= 0) {
                    int colon = json.IndexOf(':', idx);
                    int q1 = json.IndexOf('\"', colon);
                    int q2 = json.IndexOf('\"', q1 + 1);
                    if (q1 >= 0 && q2 > q1) return json.Substring(q1 + 1, q2 - q1 - 1).Trim();
                }
            } catch {}
        }
        return "default";
    }

    private void SetOutputDevice(string deviceName) {
        try {
            string configPath = @"D:\PROYECTOS IA\TEXTOaVoz\speak-config.json";
            if (File.Exists(configPath)) {
                string json = File.ReadAllText(configPath);
                if (json.IndexOf("\"OutputDevice\"", StringComparison.OrdinalIgnoreCase) >= 0) {
                    json = System.Text.RegularExpressions.Regex.Replace(
                        json,
                        "(\"OutputDevice\"\\s*:\\s*\")[^\"]*(\")",
                        "${1}" + deviceName + "${2}"
                    );
                } else {
                    int lastBrace = json.LastIndexOf('}');
                    if (lastBrace > 0) {
                        string insert = ",\n  \"OutputDevice\": \"" + deviceName + "\"\n}";
                        json = json.Substring(0, lastBrace) + insert;
                    }
                }
                File.WriteAllText(configPath, json, System.Text.Encoding.UTF8);
                Log("Dispositivo de salida actualizado a: " + deviceName);
            }
            BuildDeviceSubmenu(_deviceSubmenu);
            ThreadPool.QueueUserWorkItem(_ => {
                int devId = WaveOutPlayer.ResolveOutputDevice();
                WaveOutPlayer.PlayChime(devId);
            });
        } catch (Exception ex) {
            Log("ERROR guardando dispositivo de salida: " + ex.Message);
        }
    }

    private void BuildDeviceSubmenu(MenuItem parent) {
        parent.MenuItems.Clear();
        string current = GetConfiguredOutputDevice();

        MenuItem defItem = new MenuItem("Predeterminado de Windows (Mezclador)", (s, e) => SetOutputDevice("default"));
        if (string.IsNullOrEmpty(current) || current.Equals("default", StringComparison.OrdinalIgnoreCase)) {
            defItem.Checked = true;
        }
        parent.MenuItems.Add(defItem);

        uint numDevs = WaveOutPlayer.waveOutGetNumDevs();
        for (uint i = 0; i < numDevs; i++) {
            WaveOutPlayer.WAVEOUTCAPS caps = new WaveOutPlayer.WAVEOUTCAPS();
            WaveOutPlayer.waveOutGetDevCaps((IntPtr)i, ref caps, (uint)Marshal.SizeOf(caps));
            string name = caps.szPname;

            MenuItem item = new MenuItem(name, (s, e) => SetOutputDevice(name));
            if (!string.IsNullOrEmpty(current) && name.IndexOf(current, StringComparison.OrdinalIgnoreCase) >= 0) {
                item.Checked = true;
                defItem.Checked = false;
            }
            parent.MenuItems.Add(item);
        }
    }

    private string GetConfiguredEngine() {
        string configPath = @"D:\PROYECTOS IA\TEXTOaVoz\speak-config.json";
        if (File.Exists(configPath)) {
            try {
                string json = File.ReadAllText(configPath);
                int idx = json.IndexOf("\"Engine\"", StringComparison.OrdinalIgnoreCase);
                if (idx >= 0) {
                    int colon = json.IndexOf(':', idx);
                    int q1 = json.IndexOf('\"', colon);
                    int q2 = json.IndexOf('\"', q1 + 1);
                    if (q1 >= 0 && q2 > q1) return json.Substring(q1 + 1, q2 - q1 - 1).Trim().ToLowerInvariant();
                }
            } catch {}
        }
        return "piper";
    }

    private void SetEngine(string engine) {
        try {
            string configPath = @"D:\PROYECTOS IA\TEXTOaVoz\speak-config.json";
            if (File.Exists(configPath)) {
                string json = File.ReadAllText(configPath);
                if (json.IndexOf("\"Engine\"", StringComparison.OrdinalIgnoreCase) >= 0) {
                    json = System.Text.RegularExpressions.Regex.Replace(
                        json,
                        "(\"Engine\"\\s*:\\s*\")[^\"]*(\")",
                        "${1}" + engine + "${2}",
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase
                    );
                } else {
                    int lastBrace = json.LastIndexOf('}');
                    if (lastBrace > 0) {
                        string insert = ",\n  \"Engine\": \"" + engine + "\"\n}";
                        json = json.Substring(0, lastBrace) + insert;
                    }
                }
                File.WriteAllText(configPath, json, System.Text.Encoding.UTF8);
                Log("Motor de voz actualizado en config a: " + engine);
            }
            if (_engineSubmenu != null) {
                BuildEngineSubmenu(_engineSubmenu);
            }
            if (engine == "grok" || engine == "xai") {
                string currentApiKey = GetConfiguredGrokKey();
                if (string.IsNullOrEmpty(currentApiKey)) {
                    SetGrokErrorState(true, "Falta GrokApiKey en speak-config.json");
                    _trayIcon.ShowBalloonTip(3500, "Motor Grok (Sin API Key)", "⚠️ Grok (xAI) seleccionado pero falta GrokApiKey. El icono parpadeará y no se reproducirá voz hasta configurarla.", ToolTipIcon.Warning);
                } else {
                    SetGrokErrorState(false, null);
                    _trayIcon.ShowBalloonTip(2000, "Motor de Voz Antigravity", "Activo: Grok API (xAI Cloud Multilingüe)", ToolTipIcon.Info);
                }
            } else {
                SetGrokErrorState(false, null);
                if (engine == "windows") {
                    _trayIcon.ShowBalloonTip(2000, "Motor de Voz Antigravity", "Activo: Windows OneCore", ToolTipIcon.Info);
                } else {
                    _trayIcon.ShowBalloonTip(2000, "Motor de Voz Antigravity", "Activo: Piper (Neuronal Local)", ToolTipIcon.Info);
                }
            }
        } catch (Exception ex) {
            Log("ERROR guardando Motor en config: " + ex.Message);
        }
    }

    private string GetConfiguredGrokModel() {
        string configPath = @"D:\PROYECTOS IA\TEXTOaVoz\speak-config.json";
        if (File.Exists(configPath)) {
            try {
                string json = File.ReadAllText(configPath);
                int idx = json.IndexOf("\"GrokModel\"", StringComparison.OrdinalIgnoreCase);
                if (idx >= 0) {
                    int colon = json.IndexOf(':', idx);
                    int q1 = json.IndexOf('\"', colon);
                    int q2 = json.IndexOf('\"', q1 + 1);
                    if (q1 >= 0 && q2 > q1) return json.Substring(q1 + 1, q2 - q1 - 1).Trim();
                }
            } catch {}
        }
        return "grok-tts";
    }

    private void SetGrokModel(string model) {
        try {
            string configPath = @"D:\PROYECTOS IA\TEXTOaVoz\speak-config.json";
            if (File.Exists(configPath)) {
                string json = File.ReadAllText(configPath);
                if (json.IndexOf("\"GrokModel\"", StringComparison.OrdinalIgnoreCase) >= 0) {
                    json = System.Text.RegularExpressions.Regex.Replace(
                        json,
                        "(\"GrokModel\"\\s*:\\s*\")[^\"]*(\")",
                        "${1}" + model + "${2}",
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase
                    );
                } else {
                    int lastBrace = json.LastIndexOf('}');
                    if (lastBrace > 0) {
                        string insert = ",\n  \"GrokModel\": \"" + model + "\"\n}";
                        json = json.Substring(0, lastBrace) + insert;
                    }
                }
                File.WriteAllText(configPath, json, System.Text.Encoding.UTF8);
                Log("Modelo Grok actualizado en config a: " + model);
            }
            if (_engineSubmenu != null) {
                BuildEngineSubmenu(_engineSubmenu);
            }
            _trayIcon.ShowBalloonTip(2000, "Modelo Grok Seleccionado", model, ToolTipIcon.Info);
        } catch (Exception ex) {
            Log("ERROR guardando GrokModel en config: " + ex.Message);
        }
    }

    private string GetConfiguredGrokVoice() {
        string configPath = @"D:\PROYECTOS IA\TEXTOaVoz\speak-config.json";
        if (File.Exists(configPath)) {
            try {
                string json = File.ReadAllText(configPath);
                int idx = json.IndexOf("\"GrokVoice\"", StringComparison.OrdinalIgnoreCase);
                if (idx >= 0) {
                    int colon = json.IndexOf(':', idx);
                    int q1 = json.IndexOf('\"', colon);
                    int q2 = json.IndexOf('\"', q1 + 1);
                    if (q1 >= 0 && q2 > q1) return json.Substring(q1 + 1, q2 - q1 - 1).Trim();
                }
            } catch {}
        }
        return "eve";
    }

    private void SetGrokVoice(string voice) {
        try {
            string configPath = @"D:\PROYECTOS IA\TEXTOaVoz\speak-config.json";
            if (File.Exists(configPath)) {
                string json = File.ReadAllText(configPath);
                if (json.IndexOf("\"GrokVoice\"", StringComparison.OrdinalIgnoreCase) >= 0) {
                    json = System.Text.RegularExpressions.Regex.Replace(
                        json,
                        "(\"GrokVoice\"\\s*:\\s*\")[^\"]*(\")",
                        "${1}" + voice + "${2}",
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase
                    );
                } else {
                    int lastBrace = json.LastIndexOf('}');
                    if (lastBrace > 0) {
                        string insert = ",\n  \"GrokVoice\": \"" + voice + "\"\n}";
                        json = json.Substring(0, lastBrace) + insert;
                    }
                }
                File.WriteAllText(configPath, json, System.Text.Encoding.UTF8);
                Log("Voz Grok actualizada en config a: " + voice);
            }
            if (_engineSubmenu != null) {
                BuildEngineSubmenu(_engineSubmenu);
            }
            _trayIcon.ShowBalloonTip(2000, "Voz Grok Seleccionada", voice, ToolTipIcon.Info);
        } catch (Exception ex) {
            Log("ERROR guardando GrokVoice en config: " + ex.Message);
        }
    }

    private string GetConfiguredPiperVoice() {
        string configPath = @"D:\PROYECTOS IA\TEXTOaVoz\speak-config.json";
        if (File.Exists(configPath)) {
            try {
                string json = File.ReadAllText(configPath);
                int idx = json.IndexOf("\"Voice\"", StringComparison.OrdinalIgnoreCase);
                if (idx >= 0) {
                    int colon = json.IndexOf(':', idx);
                    int q1 = json.IndexOf('\"', colon);
                    int q2 = json.IndexOf('\"', q1 + 1);
                    if (q1 >= 0 && q2 > q1) return json.Substring(q1 + 1, q2 - q1 - 1).Trim();
                }
            } catch {}
        }
        return "es_MX-claude-high";
    }

    private void SetPiperVoice(string voice) {
        try {
            string configPath = @"D:\PROYECTOS IA\TEXTOaVoz\speak-config.json";
            if (File.Exists(configPath)) {
                string json = File.ReadAllText(configPath);
                if (json.IndexOf("\"Voice\"", StringComparison.OrdinalIgnoreCase) >= 0) {
                    json = System.Text.RegularExpressions.Regex.Replace(
                        json,
                        "(\"Voice\"\\s*:\\s*\")[^\"]*(\")",
                        "${1}" + voice + "${2}",
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase
                    );
                } else {
                    int lastBrace = json.LastIndexOf('}');
                    if (lastBrace > 0) {
                        string insert = ",\n  \"Voice\": \"" + voice + "\"\n}";
                        json = json.Substring(0, lastBrace) + insert;
                    }
                }
                File.WriteAllText(configPath, json, System.Text.Encoding.UTF8);
                Log("Voz Piper actualizada en config a: " + voice);
            }
            if (_engineSubmenu != null) {
                BuildEngineSubmenu(_engineSubmenu);
            }
            _trayIcon.ShowBalloonTip(2000, "Voz Piper Seleccionada", voice, ToolTipIcon.Info);
        } catch (Exception ex) {
            Log("ERROR guardando Voice en config: " + ex.Message);
        }
    }

    private void BuildEngineSubmenu(MenuItem parent) {
        parent.MenuItems.Clear();
        string current = GetConfiguredEngine();
        string curPiperVoice = GetConfiguredPiperVoice();
        string curGrokModel = GetConfiguredGrokModel();
        string curGrokVoice = GetConfiguredGrokVoice();

        MenuItem piperItem = new MenuItem("Piper (Neuronal Local - Español MX)", (s, e) => SetEngine("piper"));
        MenuItem grokItem = new MenuItem("Grok API (xAI Cloud - Multilingüe Español)", (s, e) => SetEngine("grok"));
        MenuItem winItem = new MenuItem("Windows OneCore (Nativo)", (s, e) => SetEngine("windows"));

        if (current.Equals("grok", StringComparison.OrdinalIgnoreCase) || current.Equals("xai", StringComparison.OrdinalIgnoreCase)) {
            grokItem.Checked = true;
        } else if (current.Equals("windows", StringComparison.OrdinalIgnoreCase)) {
            winItem.Checked = true;
        } else {
            piperItem.Checked = true;
        }

        parent.MenuItems.Add(piperItem);
        parent.MenuItems.Add(grokItem);
        parent.MenuItems.Add(winItem);
        parent.MenuItems.Add("-");

        // Submenú para seleccionar la Voz de Piper (Local ONNX)
        MenuItem piperVoicesSubmenu = new MenuItem("Voz de Piper activa (Local)");
        string piperVoicesDir = @"D:\PROYECTOS IA\TEXTOaVoz\piper\voices";
        if (Directory.Exists(piperVoicesDir)) {
            string[] onnxFiles = Directory.GetFiles(piperVoicesDir, "*.onnx");
            Array.Sort(onnxFiles, StringComparer.OrdinalIgnoreCase);
            foreach (string f in onnxFiles) {
                string baseName = Path.GetFileNameWithoutExtension(f);
                MenuItem pvItem = new MenuItem(baseName, (s, e) => SetPiperVoice(baseName));
                if (curPiperVoice.Equals(baseName, StringComparison.OrdinalIgnoreCase)) {
                    pvItem.Checked = true;
                }
                piperVoicesSubmenu.MenuItems.Add(pvItem);
            }
        }
        parent.MenuItems.Add(piperVoicesSubmenu);

        // Submenú para seleccionar el Modelo de Grok
        MenuItem grokModelsSubmenu = new MenuItem("Modelo Grok TTS activo");
        string[] availableModels = new string[] {
            "grok-tts",
            "grok-voice"
        };
        string[] modelLabels = new string[] {
            "Grok TTS (grok-tts)",
            "Grok Voice (grok-voice)"
        };
        for (int i = 0; i < availableModels.Length; i++) {
            string mId = availableModels[i];
            MenuItem mItem = new MenuItem(modelLabels[i], (s, e) => SetGrokModel(mId));
            if (curGrokModel.Equals(mId, StringComparison.OrdinalIgnoreCase)) {
                mItem.Checked = true;
            }
            grokModelsSubmenu.MenuItems.Add(mItem);
        }
        parent.MenuItems.Add(grokModelsSubmenu);

        // Submenú para seleccionar la Voz de Grok (xAI)
        MenuItem grokVoicesSubmenu = new MenuItem("Voz de Grok activa");
        string[] availableVoices = new string[] {
            "iris", "eve", "ara", "luna", "carina", "celeste", "aurora", "liora", "ursa", "lumen", "lux",
            "-",
            "leo", "rex", "sal", "altair", "atlas", "castor", "cosmo", "helios", "helix", "kepler", "naksh", "orion", "perseus", "rigel", "sirius", "zagan", "zenith"
        };
        string[] voiceLabels = new string[] {
            "iris (Femenino - Amigable y encantadora)",
            "eve (Femenino - Energética y animada)",
            "ara (Femenino - Cálida y conversacional)",
            "luna (Femenino - Gentil y pausada)",
            "carina (Femenino - Suave y empática)",
            "celeste (Femenino - Compasiva y segura)",
            "aurora (Femenino - Serena y radiante)",
            "liora (Femenino - Calma y luminosa)",
            "ursa (Femenino - Cálida y firme)",
            "lumen (Femenino - Articulada y envolvente)",
            "lux (Femenino - Brillante y clara)",
            "-",
            "leo (Masculino - Autoritario y firme)",
            "rex (Masculino - Claro y profesional)",
            "sal (Masculino - Suave y equilibrado)",
            "altair (Masculino - Elegante y refinado)",
            "atlas (Masculino - Seguro y profundo)",
            "castor (Masculino - Carismático y cercano)",
            "cosmo (Masculino - Curioso y dinámico)",
            "helios (Masculino - Energético y versátil)",
            "helix (Masculino - Audaz y dinámico)",
            "kepler (Masculino - Carismático e inventivo)",
            "naksh (Masculino - Cálido y reflexivo)",
            "orion (Masculino - Cinematográfico y resonante)",
            "perseus (Masculino - Firme y expresivo)",
            "rigel (Masculino - Preciso y profesional)",
            "sirius (Masculino - Ágil e ingenioso)",
            "zagan (Masculino - Potente y dramático)",
            "zenith (Masculino - Enfocado y directo)"
        };
        for (int i = 0; i < availableVoices.Length; i++) {
            string vName = availableVoices[i];
            if (vName == "-") {
                grokVoicesSubmenu.MenuItems.Add("-");
                continue;
            }
            MenuItem vItem = new MenuItem(voiceLabels[i], (s, e) => SetGrokVoice(vName));
            if (curGrokVoice.Equals(vName, StringComparison.OrdinalIgnoreCase)) {
                vItem.Checked = true;
            }
            grokVoicesSubmenu.MenuItems.Add(vItem);
        }
        parent.MenuItems.Add(grokVoicesSubmenu);

        parent.MenuItems.Add("-");
        parent.MenuItems.Add(new MenuItem("📝 Abrir speak-config.json (Pegar API Key)...", (s, e) => {
            try {
                Process.Start("notepad.exe", @"D:\PROYECTOS IA\TEXTOaVoz\speak-config.json");
            } catch {}
        }));
        parent.MenuItems.Add(new MenuItem("🌐 Obtener API Key en console.x.ai...", (s, e) => {
            try {
                Process.Start(new ProcessStartInfo {
                    FileName = "https://console.x.ai/api-keys",
                    UseShellExecute = true
                });
            } catch {}
        }));
    }

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        bool okF9 = RegisterHotKey(this.Handle, HOTKEY_ID_F9, MOD_NOREPEAT, VK_F9);
        bool okF8 = RegisterHotKey(this.Handle, HOTKEY_ID_F8, MOD_NOREPEAT, VK_F8);
        Log("Servicio iniciado. RegisterHotKey F9=" + okF9 + " | F8=" + okF8);
    }

    protected override void SetVisibleCore(bool value) {
        if (!this.IsHandleCreated) {
            this.CreateHandle();
        }
        base.SetVisibleCore(false);
    }

    protected override void WndProc(ref Message m) {
        if (m.Msg == WM_COPYDATA) {
            try {
                COPYDATASTRUCT cds = (COPYDATASTRUCT)Marshal.PtrToStructure(m.LParam, typeof(COPYDATASTRUCT));
                string cmd = Marshal.PtrToStringUni(cds.lpData);
                Log("WM_COPYDATA recibido IPC: " + cmd);
                if (!string.IsNullOrEmpty(cmd)) {
                    if (cmd.StartsWith("READ:", StringComparison.OrdinalIgnoreCase)) {
                        string mode = cmd.Substring(5).Trim();
                        TriggerReadMode(mode);
                    } else if (cmd.Equals("STOP", StringComparison.OrdinalIgnoreCase)) {
                        StopCurrentSpeech();
                    } else if (cmd.StartsWith("GROK_ERROR:", StringComparison.OrdinalIgnoreCase) || cmd.StartsWith("GROQ_ERROR:", StringComparison.OrdinalIgnoreCase)) {
                        string err = cmd.Substring(cmd.IndexOf(':') + 1).Trim();
                        SetGrokErrorState(true, err);
                    } else if (cmd.Equals("GROK_OK", StringComparison.OrdinalIgnoreCase) || cmd.Equals("GROQ_OK", StringComparison.OrdinalIgnoreCase)) {
                        SetGrokErrorState(false, null);
                    } else if (cmd.StartsWith("BEEP:", StringComparison.OrdinalIgnoreCase)) {
                        string bType = cmd.Substring(5).Trim();
                        ThreadPool.QueueUserWorkItem(_ => {
                            int devId = WaveOutPlayer.ResolveOutputDevice();
                            WaveOutPlayer.PlayBeepByName(bType, devId);
                        });
                    }
                }
                m.Result = (IntPtr)1;
                return;
            } catch (Exception ex) {
                Log("ERROR procesando WM_COPYDATA: " + ex.Message);
            }
        }

        if (m.Msg == WM_HOTKEY) {
            int id = m.WParam.ToInt32();
            if (id == HOTKEY_ID_F9) {
                // Caso A: Temporizador corriendo -> Segunda pulsación (DOBLE PULSACIÓN RÁPIDA DE F9)
                // Permite alternar la autolectura EN CUALQUIER MOMENTO, incluso si estaba leyendo
                if (_f9Timer.Enabled) {
                    _f9Timer.Stop();
                    _f9StoppedSpeech = false;
                    Log("WM_HOTKEY: Doble pulsación rápida de F9 detectada -> Toggle Autolectura.");
                    ToggleAutoSpeak();
                }
                // Caso B: Primera pulsación de F9
                else {
                    // Si hay lectura en curso (por proceso activo, mutex de sistema o reproducción de audio), detenerla inmediatamente al 1er toque
                    bool isCurrentlySpeaking = IsSpeaking();
                    if (isCurrentlySpeaking) {
                        Log("WM_HOTKEY: F9 presionado durante locución activa -> Deteniendo locución de inmediato (a la espera de posible 2do toque).");
                        StopCurrentSpeech();
                        _f9StoppedSpeech = true;
                    } else {
                        _f9StoppedSpeech = false;
                    }

                    // Iniciar ventana para detectar si es pulsación simple o el inicio de doble pulsación
                    _f9Timer.Start();
                }
            } else if (id == HOTKEY_ID_F8) {
                Log("WM_HOTKEY: F8 presionado (Selección Windows).");
                TriggerReadSelection();
            }
        }
        base.WndProc(ref m);
    }

    private bool IsSpeaking() {
        lock (_speechLock) {
            if (_activeSpeechProc != null && !_activeSpeechProc.HasExited) return true;
        }
        if (IsSpeakerLockHeld()) return true;
        try {
            int myPid = Process.GetCurrentProcess().Id;
            var agyProcs = Process.GetProcessesByName("AntigravityF9");
            foreach (var p in agyProcs) {
                if (p.Id != myPid) return true;
            }
            if (Process.GetProcessesByName("piper").Length > 0) return true;
        } catch {}
        return false;
    }

    private bool StopCurrentSpeech(bool clearQueue = true) {
        if (clearQueue) {
            ClearAutoReadQueue("Lectura detenida");
        }
        bool stopped = false;
        lock (_speechLock) {
            if (_activeSpeechProc != null) {
                try {
                    if (!_activeSpeechProc.HasExited) {
                        Log("Lectura en curso detectada (PID=" + _activeSpeechProc.Id + "). Deteniendo con taskkill...");
                        Process.Start(new ProcessStartInfo {
                            FileName = "taskkill.exe",
                            Arguments = "/F /T /PID " + _activeSpeechProc.Id,
                            CreateNoWindow = true,
                            UseShellExecute = false
                        }).WaitForExit(1000);
                        stopped = true;
                    }
                } catch {}
                _activeSpeechProc = null;
            }
        }

        // 1. Matar cualquier proceso reproductor secundario de AntigravityF9 (-Play)
        try {
            int myPid = Process.GetCurrentProcess().Id;
            var agyProcs = Process.GetProcessesByName("AntigravityF9");
            foreach (var p in agyProcs) {
                if (p.Id != myPid) {
                    try {
                        Log("Deteniendo proceso de reproducción de audio secundario PID=" + p.Id);
                        p.Kill();
                        stopped = true;
                    } catch {}
                }
            }
        } catch {}

        // 2. Matar cualquier proceso huérfano de piper.exe
        try {
            var piperProcs = Process.GetProcessesByName("piper");
            foreach (var p in piperProcs) {
                try {
                    Log("Deteniendo proceso de síntesis piper PID=" + p.Id);
                    p.Kill();
                    stopped = true;
                } catch {}
            }
        } catch {}

        return stopped;
    }

    public void TriggerReadMode(string mode) {
        try {
            StopCurrentSpeech();

            // Bip 1: Empezó a leer / procesar (F9) - Directo en 0ms
            ThreadPool.QueueUserWorkItem(_ => {
                WaveOutPlayer.PlayBeepByName("start", -1);
            });

            lock (_speechLock) {
                Log("Iniciando lectura de Antigravity (Modo: " + mode + ")...");
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "powershell.exe";
                string noTransFlag = _autoTranslateEnabled ? "" : " -NoTranslate"; psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"D:\\PROYECTOS IA\\TEXTOaVoz\\read-last.ps1\" -Mode \"" + mode + "\"" + noTransFlag;
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                _activeSpeechProc = Process.Start(psi);
                Log("Proceso F9 lanzado PID=" + _activeSpeechProc.Id + " (Modo=" + mode + ")");
            }
        } catch (Exception ex) {
            Log("ERROR en TriggerReadMode: " + ex.Message);
        }
    }

    private void TriggerReadAntigravity() {
        TriggerReadMode("last");
    }

    private void TriggerReadSelection() {
        try {
            if (StopCurrentSpeech()) return;

            // Bip 1 INMEDIATO: Feedback táctil/auditivo instantáneo en 0ms al presionar F8 (WAVE_MAPPER directo sin I/O de disco)
            ThreadPool.QueueUserWorkItem(_ => {
                WaveOutPlayer.PlayBeepByName("start", -1);
            });

            Thread captureThread = new Thread(() => {
                try {
                    string selectedText = ExtractSelectedTextFast();
                    if (string.IsNullOrWhiteSpace(selectedText)) {
                        Log("No se detectó texto seleccionado tras pulsar F8.");
                        return;
                    }

                    Log("Texto seleccionado detectado (" + selectedText.Length + " caracteres).");

                    string tempFile = Path.Combine(Path.GetTempPath(), "antigravity_selection_" + Guid.NewGuid().ToString("N") + ".txt");
                    File.WriteAllText(tempFile, selectedText, System.Text.Encoding.UTF8);

                    lock (_speechLock) {
                        ProcessStartInfo psi = new ProcessStartInfo();
                        psi.FileName = "powershell.exe";
                        string noTransFlag = _autoTranslateEnabled ? "" : " -NoTranslate";
                        psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"D:\\PROYECTOS IA\\TEXTOaVoz\\speak.ps1\" -InputFile \"" + tempFile + "\"" + noTransFlag;
                        psi.CreateNoWindow = true;
                        psi.UseShellExecute = false;
                        _activeSpeechProc = Process.Start(psi);
                        Log("Proceso F8 lanzado PID=" + _activeSpeechProc.Id);
                    }
                } catch (Exception ex) {
                    Log("ERROR en hilo TriggerReadSelection: " + ex.Message);
                }
            });
            captureThread.IsBackground = true;
            captureThread.Start();
        } catch (Exception ex) {
            Log("ERROR en TriggerReadSelection: " + ex.Message);
        }
    }

    private string ExtractSelectedTextFast() {
        try {
            uint seqBefore = GetClipboardSequenceNumber();

            // Enviar Ctrl+C de forma instantánea a la ventana en foco
            keybd_event(VK_CONTROL, 0, 0, UIntPtr.Zero);
            keybd_event(VK_C, 0, 0, UIntPtr.Zero);
            keybd_event(VK_C, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            keybd_event(VK_CONTROL, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);

            // Esperar activamente cambio de secuencia en portapapeles (máximo 200ms)
            for (int i = 0; i < 20; i++) {
                Thread.Sleep(10);
                if (GetClipboardSequenceNumber() != seqBefore) break;
            }

            // Lectura directa en memoria de Win32 sin OLE ni bloqueos COM RPC (0 a 15ms)
            string capturedText = null;
            for (int retry = 0; retry < 12; retry++) {
                if (OpenClipboard(IntPtr.Zero)) {
                    try {
                        if (IsClipboardFormatAvailable(CF_UNICODETEXT)) {
                            IntPtr hData = GetClipboardData(CF_UNICODETEXT);
                            if (hData != IntPtr.Zero) {
                                IntPtr pText = GlobalLock(hData);
                                if (pText != IntPtr.Zero) {
                                    try {
                                        capturedText = Marshal.PtrToStringUni(pText);
                                    } finally {
                                        GlobalUnlock(hData);
                                    }
                                }
                            }
                        }
                    } finally {
                        CloseClipboard();
                    }
                    if (!string.IsNullOrWhiteSpace(capturedText)) break;
                }
                Thread.Sleep(15);
            }

            if (!string.IsNullOrWhiteSpace(capturedText)) {
                Log("Selección capturada vía Win32 Nativo Ultrarrápido (" + capturedText.Length + " caracteres).");
                return capturedText.Trim();
            }
        } catch (Exception ex) {
            Log("Captura de texto Win32 falló: " + ex.Message);
        }

        return null;
    }

    // ==============================================================================
    // TRANSCRIPT WATCHER: Autolectura 100% autónoma en segundo plano sin hooks
    // ==============================================================================
    private void SetupTranscriptWatchers() {
        try {
            string userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string[] targetDirs = new string[] {
                Path.Combine(userHome, @".gemini\antigravity\brain"),
                Path.Combine(userHome, @".gemini\antigravity-ide\brain")
            };

            foreach (string dir in targetDirs) {
                if (Directory.Exists(dir)) {
                    string captureDir = dir;
                    System.Threading.ThreadPool.QueueUserWorkItem(_ => InitializeExistingTranscripts(captureDir));

                    FileSystemWatcher watcher = new FileSystemWatcher(dir, "transcript.jsonl");
                    watcher.IncludeSubdirectories = true;
                    watcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName;
                    watcher.Changed += OnTranscriptChanged;
                    watcher.Created += OnTranscriptChanged;
                    watcher.EnableRaisingEvents = true;
                    _transcriptWatchers.Add(watcher);
                    Log("Transcript Watcher autónomo activo sobre: " + dir);
                }
            }
        } catch (Exception ex) {
            Log("ERROR en SetupTranscriptWatchers: " + ex.Message);
        }
    }

    private void InitializeExistingTranscripts(string rootDir) {
        try {
            if (!Directory.Exists(rootDir)) return;
            string[] files = Directory.GetFiles(rootDir, "transcript.jsonl", SearchOption.AllDirectories);
            foreach (var file in files) {
                string lastLine = ReadLastNonEmptyLine(file);
                if (!string.IsNullOrWhiteSpace(lastLine)) {
                    var stepMatch = Regex.Match(lastLine, "\"step_index\"\\s*:\\s*(\\d+)");
                    if (stepMatch.Success) {
                        int step = int.Parse(stepMatch.Groups[1].Value);
                        lock (_watcherLock) {
                            _lastSpokenSteps[file] = step;
                        }
                    }
                }
            }
            Log("Indexados " + _lastSpokenSteps.Count + " transcripts previos en " + rootDir);
        } catch (Exception ex) {
            Log("InitializeExistingTranscripts error: " + ex.Message);
        }
    }

    private void OnTranscriptChanged(object sender, FileSystemEventArgs e) {
        if (!_autoSpeakEnabled) return;
        string path = e.FullPath;
        if (!path.EndsWith("transcript.jsonl", StringComparison.OrdinalIgnoreCase)) return;
        ScheduleTranscriptCheck(path);
    }

    private void ScheduleTranscriptCheck(string fullPath) {
        lock (_watcherLock) {
            if (!_autoSpeakEnabled) return;

            System.Threading.Timer oldTimer;
            if (_debounceTimers.TryGetValue(fullPath, out oldTimer)) {
                oldTimer.Dispose();
                _debounceTimers.Remove(fullPath);
            }

            var timer = new System.Threading.Timer(_ => {
                lock (_watcherLock) {
                    if (_debounceTimers.ContainsKey(fullPath)) {
                        _debounceTimers[fullPath].Dispose();
                        _debounceTimers.Remove(fullPath);
                    }
                }
                ProcessTranscriptFile(fullPath);
            }, null, 250, Timeout.Infinite);

            _debounceTimers[fullPath] = timer;
        }
    }

    private bool IsSpeakerLockHeld() {
        lock (_speechLock) {
            if (_activeSpeechProc != null && !_activeSpeechProc.HasExited) {
                return true;
            }
        }
        try {
            Mutex m;
            if (Mutex.TryOpenExisting(@"Global\AntigravitySpeakerLock", out m)) {
                using (m) {
                    try {
                        if (!m.WaitOne(0, false)) {
                            return true;
                        }
                        m.ReleaseMutex();
                        return false;
                    } catch (AbandonedMutexException) {
                        try { m.ReleaseMutex(); } catch {}
                        return false;
                    }
                }
            }
        } catch {}
        return false;
    }

    private List<string> ReadRecentLines(string filePath, int maxLines) {
        List<string> result = new List<string>();
        for (int retry = 0; retry < 5; retry++) {
            try {
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
                    if (fs.Length == 0) return result;
                    using (var reader = new StreamReader(fs, System.Text.Encoding.UTF8)) {
                        long seekPos = Math.Max(0, fs.Length - 262144); // 256 KB de historial reciente
                        if (seekPos > 0) {
                            fs.Seek(seekPos, SeekOrigin.Begin);
                            reader.DiscardBufferedData();
                            reader.ReadLine();
                        }
                        string line;
                        while ((line = reader.ReadLine()) != null) {
                            if (!string.IsNullOrWhiteSpace(line)) result.Add(line);
                        }
                        if (result.Count > maxLines) {
                            result = result.GetRange(result.Count - maxLines, maxLines);
                        }
                        return result;
                    }
                }
            } catch (IOException) {
                Thread.Sleep(50);
            } catch {
                return result;
            }
        }
        return result;
    }

    private bool IsTriggeredBySpeakCommand(string filePath) {
        try {
            var lines = ReadRecentLines(filePath, 35);
            // 1. Si en las líneas recientes alguien ejecutó read-last.ps1 o speak.ps1, omitir autolectura
            for (int i = lines.Count - 1; i >= 0; i--) {
                string l = lines[i];
                if (l.IndexOf("read-last.ps1", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    l.IndexOf("read-last", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    l.IndexOf("AntigravitySpeakerLock", StringComparison.OrdinalIgnoreCase) >= 0) {
                    return true;
                }
            }

            // 2. Buscar en los últimos 3 USER_INPUT si el usuario solicitó lectura (/leer, /leeme, /speak, léeme)
            int userInputsChecked = 0;
            for (int i = lines.Count - 1; i >= 0; i--) {
                string l = lines[i];
                if (l.Contains("\"type\":\"USER_INPUT\"")) {
                    if (Regex.IsMatch(l, @"(?i)(?:^|[\s""\\n/])(?:/leeme|/leer|/speak|leeme|léeme)\b")) {
                        return true;
                    }
                    userInputsChecked++;
                    if (userInputsChecked >= 3) break;
                }
            }

            // 3. Si la respuesta del modelo que acaba de terminar indica que está reproduciendo en voz alta
            if (lines.Count > 0) {
                string last = lines[lines.Count - 1];
                if (Regex.IsMatch(last, @"(?i)(?:iniciando la lectura|reproduciendo en voz alta|lectura por voz)")) {
                    return true;
                }
            }
        } catch {}
        return false;
    }

    private void ProcessTranscriptFile(string fullPath) {
        try {
            if (!_autoSpeakEnabled) return;
            if (!File.Exists(fullPath)) return;

            string lastLine = ReadLastNonEmptyLine(fullPath);
            if (string.IsNullOrWhiteSpace(lastLine)) return;

            // 1. Debe ser respuesta del modelo
            if (!lastLine.Contains("\"type\":\"PLANNER_RESPONSE\"")) return;
            if (!lastLine.Contains("\"source\":\"MODEL\"")) return;
            if (!lastLine.Contains("\"status\":\"DONE\"")) return;

            // 2. Omitir si aún está ejecutando herramientas intermedias (salvo si es una pregunta interactiva que espera al usuario, como ask_question)
            bool isAskQuestion = lastLine.IndexOf("\"ask_question\"", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!isAskQuestion) {
                if (lastLine.Contains("\"tool_calls\":[{\"") || Regex.IsMatch(lastLine, "\"tool_calls\"\\s*:\\s*\\[\\s*\\{")) {
                    return;
                }
            }

            // 3. Extraer step_index
            var stepMatch = Regex.Match(lastLine, "\"step_index\"\\s*:\\s*(\\d+)");
            if (!stepMatch.Success) return;
            int stepIndex = int.Parse(stepMatch.Groups[1].Value);

            // 4. Verificar si ya fue hablado
            int lastStep;
            lock (_watcherLock) {
                if (_lastSpokenSteps.TryGetValue(fullPath, out lastStep) && stepIndex <= lastStep) {
                    return;
                }
            }

            // 5. Verificar timestamp de creación (evitar leer historial antiguo en reinicio)
            var dateMatch = Regex.Match(lastLine, "\"created_at\"\\s*:\\s*\"([^\"]+)\"");
            if (dateMatch.Success) {
                DateTime createdAtUtc;
                if (DateTime.TryParse(dateMatch.Groups[1].Value, null, System.Globalization.DateTimeStyles.RoundtripKind, out createdAtUtc)) {
                    if (createdAtUtc < _serviceStartTime.AddSeconds(-10)) {
                        lock (_watcherLock) {
                            _lastSpokenSteps[fullPath] = stepIndex;
                        }
                        return;
                    }
                }
            }

            // 5b. Verificar si el turno responde a un comando de lectura explícito (/leer, /leeme, /speak, léeme)
            if (IsTriggeredBySpeakCommand(fullPath)) {
                Log("Autolectura omitida: El turno responde a un comando de lectura (/leeme, /leer, /speak).");
                lock (_watcherLock) {
                    _lastSpokenSteps[fullPath] = stepIndex;
                }
                return;
            }

            // 6. Registrar este step como procesado y encolar para reproducción secuencial FIFO
            lock (_watcherLock) {
                _lastSpokenSteps[fullPath] = stepIndex;
            }

            EnqueueAutoRead(fullPath, stepIndex);
        } catch (Exception ex) {
            Log("ERROR en ProcessTranscriptFile: " + ex.Message);
        }
    }

    private void StartAutoReadQueueWorker() {
        if (_queueWorkerThread != null && _queueWorkerThread.IsAlive) return;
        _queueWorkerThread = new Thread(AutoReadQueueWorkerLoop);
        _queueWorkerThread.Name = "AutoReadQueueWorker";
        _queueWorkerThread.IsBackground = true;
        _queueWorkerThread.Start();
    }

    private void EnqueueAutoRead(string transcriptPath, int stepIndex) {
        if (string.IsNullOrWhiteSpace(transcriptPath) || _isShuttingDown) return;

        bool enqueued = false;
        int queueCount = 0;
        bool busy = IsSpeaking();

        lock (_queueLock) {
            if (!_autoReadQueuedSet.Contains(transcriptPath)) {
                if (_autoReadQueue.Count >= MAX_AUTO_READ_QUEUE) {
                    string dropped = _autoReadQueue.Dequeue();
                    _autoReadQueuedSet.Remove(dropped);
                    Log("Cola de lectura llena (" + MAX_AUTO_READ_QUEUE + "): descartado más antiguo -> " + dropped);
                }
                _autoReadQueue.Enqueue(transcriptPath);
                _autoReadQueuedSet.Add(transcriptPath);
                enqueued = true;
            }
            queueCount = _autoReadQueue.Count;
        }

        if (enqueued) {
            Log("Autolectura encolada" + (busy ? " (esperando fin de lectura actual)" : " (despacho inmediato)") +
                ": step=" + stepIndex + " | en cola=" + queueCount + " -> " + transcriptPath);
        } else {
            Log("Autolectura ya en cola (delta se leerá al despachar): step=" + stepIndex + " | en cola=" + queueCount + " -> " + transcriptPath);
        }

        try { _queueSignal.Set(); } catch {}
    }

    private void ClearAutoReadQueue(string reason) {
        int cleared = 0;
        lock (_queueLock) {
            cleared = _autoReadQueue.Count;
            _autoReadQueue.Clear();
            _autoReadQueuedSet.Clear();
        }
        if (cleared > 0) {
            Log("Cola de lectura vaciada (" + cleared + " pendiente(s)): " + reason);
        }
    }

    private bool HasQueuedAutoReads() {
        lock (_queueLock) {
            return _autoReadQueue.Count > 0;
        }
    }

    private void AutoReadQueueWorkerLoop() {
        while (!_isShuttingDown) {
            try {
                if (!HasQueuedAutoReads()) {
                    _queueSignal.WaitOne(500);
                    continue;
                }

                if (!_autoSpeakEnabled) {
                    ClearAutoReadQueue("Autolectura inactiva");
                    continue;
                }

                // Esperar limpiamente mientras otra lectura (auto, F9, F8 o /leeme) esté en curso
                bool waitedForActiveSpeech = false;
                while (!_isShuttingDown && _autoSpeakEnabled && IsSpeaking()) {
                    waitedForActiveSpeech = true;
                    Process currentProc = null;
                    lock (_speechLock) {
                        currentProc = _activeSpeechProc;
                    }
                    try {
                        if (currentProc != null && !currentProc.HasExited) {
                            currentProc.WaitForExit(250);
                        } else {
                            Thread.Sleep(200);
                        }
                    } catch {
                        Thread.Sleep(200);
                    }
                }

                if (_isShuttingDown) break;
                if (!_autoSpeakEnabled) {
                    ClearAutoReadQueue("Autolectura desactivada durante espera");
                    continue;
                }

                // Breve respiro tras finalizar la lectura anterior para que el bip de cierre termine limpio
                if (waitedForActiveSpeech) {
                    Thread.Sleep(250);
                    if (_isShuttingDown || !_autoSpeakEnabled || IsSpeaking()) continue;
                }

                string nextPath = null;
                int remaining = 0;
                lock (_queueLock) {
                    if (_autoReadQueue.Count > 0) {
                        nextPath = _autoReadQueue.Dequeue();
                        _autoReadQueuedSet.Remove(nextPath);
                        remaining = _autoReadQueue.Count;
                    }
                }

                if (string.IsNullOrWhiteSpace(nextPath) || !File.Exists(nextPath)) {
                    continue;
                }

                Process proc = StartAutoReadProcess(nextPath, remaining);
                if (proc != null) {
                    while (!_isShuttingDown) {
                        try {
                            if (proc.WaitForExit(250)) break;
                        } catch {
                            break;
                        }
                    }
                }
            } catch (Exception ex) {
                Log("ERROR en AutoReadQueueWorkerLoop: " + ex.Message);
                Thread.Sleep(300);
            }
        }
    }

    private Process StartAutoReadProcess(string transcriptPath, int remainingInQueue) {
        try {
            lock (_speechLock) {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "powershell.exe";
                string noTransFlag = _autoTranslateEnabled ? "" : " -NoTranslate";
                psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"D:\\PROYECTOS IA\\TEXTOaVoz\\read-last.ps1\" -Mode \"last\" -Auto -TranscriptPath \"" + transcriptPath + "\"" + noTransFlag;
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                _activeSpeechProc = Process.Start(psi);
                Log("Proceso Autolectura lanzado PID=" + _activeSpeechProc.Id + " (restantes en cola=" + remainingInQueue + ") para " + transcriptPath);
                return _activeSpeechProc;
            }
        } catch (Exception ex) {
            Log("ERROR en StartAutoReadProcess: " + ex.Message);
            return null;
        }
    }

    private string ReadLastNonEmptyLine(string filePath) {
        for (int retry = 0; retry < 5; retry++) {
            try {
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
                    if (fs.Length == 0) return null;
                    using (var reader = new StreamReader(fs, System.Text.Encoding.UTF8)) {
                        if (fs.Length < 65536) {
                            string all = reader.ReadToEnd();
                            string[] lines = all.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                            return lines.Length > 0 ? lines[lines.Length - 1] : null;
                        }
                        long seekPos = Math.Max(0, fs.Length - 32768);
                        fs.Seek(seekPos, SeekOrigin.Begin);
                        reader.DiscardBufferedData();
                        string line;
                        string lastLine = null;
                        while ((line = reader.ReadLine()) != null) {
                            if (!string.IsNullOrWhiteSpace(line)) lastLine = line;
                        }
                        return lastLine;
                    }
                }
            } catch (IOException) {
                Thread.Sleep(60);
            } catch {
                return null;
            }
        }
        return null;
    }

    // ==============================================================================
    // MEMORIAx v3.0 HOT-PLUG ENGINE (Detección en Silicio y Notificaciones)
    // ==============================================================================
    private bool CheckMemoriaXAlive(out int pid) {
        pid = 0;
        try {
            var procs = Process.GetProcessesByName("MEMORIAx3");
            if (procs.Length == 0) procs = Process.GetProcessesByName("MEMORIAx2");
            if (procs.Length == 0) procs = Process.GetProcessesByName("memoriax");
            if (procs.Length > 0) {
                pid = procs[0].Id;
                return true;
            }

            IntPtr hMap = OpenFileMapping(FILE_MAP_READ, false, @"Local\MEMORIAx_SHM");
            if (hMap == IntPtr.Zero) hMap = OpenFileMapping(FILE_MAP_READ, false, "MEMORIAx_SHM");
            if (hMap != IntPtr.Zero) {
                CloseHandle(hMap);
                return true;
            }
        } catch {}
        return false;
    }

    private void UpdateMemoriaXMenu(bool isAlive, int pid) {
        if (_memoriaxMenuItem != null) {
            try {
                string text = isAlive 
                    ? string.Format("MEMORIAx: Conectado (SHM - PID {0})", pid)
                    : "MEMORIAx: Desconectado (Fallback)";
                if (this.IsHandleCreated) {
                    this.BeginInvoke((MethodInvoker)(() => { _memoriaxMenuItem.Text = text; }));
                } else {
                    _memoriaxMenuItem.Text = text;
                }
            } catch {}
        }
    }

    private void OnMemoriaXTimerTick(object sender, EventArgs e) {
        try {
            int currentPid;
            bool isAlive = CheckMemoriaXAlive(out currentPid);

            if (_memoriaxFirstCheck) {
                _memoriaxFirstCheck = false;
                _memoriaxWasConnected = isAlive;
                UpdateMemoriaXMenu(isAlive, currentPid);
                if (isAlive) {
                    Log(string.Format("[MEMORIAx] Conexión inicial detectada en silicio (PID: {0}).", currentPid));
                    ShowMemoriaXNotification(
                        "⚡ MEMORIAx v3.0 Conectado",
                        string.Format("Antigravity y MEMORIAx operando juntos vía Zero-Copy SHM (4.3 µs).\nPID: {0}", currentPid)
                    );
                    UpdateConnectionStateFile(true, currentPid);
                } else {
                    Log("[MEMORIAx] Inicialmente no detectado. Modo Fallback a disco activo.");
                    UpdateConnectionStateFile(false, 0);
                }
                return;
            }

            // Transición 1: OFFLINE -> ONLINE (¡Conexión en Caliente!)
            if (!_memoriaxWasConnected && isAlive) {
                _memoriaxWasConnected = true;
                UpdateMemoriaXMenu(true, currentPid);
                Log(string.Format("[MEMORIAx] ¡Conexión en caliente DETECTADA! (PID: {0})", currentPid));
                ShowMemoriaXNotification(
                    "⚡ MEMORIAx v3.0 Conectado en Caliente",
                    string.Format("Antigravity y MEMORIAx operando juntos vía Zero-Copy SHM (4.3 µs).\nPID: {0}", currentPid)
                );
                UpdateConnectionStateFile(true, currentPid);
            }
            // Transición 2: ONLINE -> OFFLINE (¡Se cerró MEMORIAx!)
            else if (_memoriaxWasConnected && !isAlive) {
                _memoriaxWasConnected = false;
                UpdateMemoriaXMenu(false, 0);
                Log("[MEMORIAx] ¡Desconexión DETECTADA! MEMORIAx se ha cerrado.");
                ShowMemoriaXNotification(
                    "⚠️ MEMORIAx Desconectado",
                    "Antigravity cambió automáticamente a memoria típica de disco (Fallback activo)."
                );
                UpdateConnectionStateFile(false, 0);
            }
        } catch (Exception ex) {
            Log("Error en OnMemoriaXTimerTick: " + ex.Message);
        }
    }

    private void ShowMemoriaXNotification(string title, string message) {
        try {
            _trayIcon.ShowBalloonTip(4500, title, message, ToolTipIcon.Info);
        } catch {}
    }

    private void UpdateConnectionStateFile(bool connected, int pid) {
        try {
            string stateFile = @"D:\PROYECTOS IA\Antigravity+MEMORIAx\connection_state.json";
            double nowUnix = (DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
            string json = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "{{\n  \"connected\": {0},\n  \"mode\": {1},\n  \"pid\": {2},\n  \"last_notified\": {3:F2}\n}}",
                connected ? "true" : "false",
                connected ? "\"shm\"" : "null",
                pid > 0 ? ("\"" + pid + "\"") : "null",
                nowUnix
            );
            File.WriteAllText(stateFile, json, System.Text.Encoding.UTF8);
        } catch {}
    }

    protected override void OnFormClosing(FormClosingEventArgs e) {
        Log("OnFormClosing disparado: CloseReason=" + e.CloseReason + ", Cancel=" + e.Cancel);
        _isShuttingDown = true;
        ClearAutoReadQueue("Cierre de servicio");
        try { _queueSignal.Set(); } catch {}
        if (_queueWorkerThread != null && _queueWorkerThread.IsAlive) {
            try { _queueWorkerThread.Join(400); } catch {}
        }
        UnregisterHotKey(this.Handle, HOTKEY_ID_F9);
        UnregisterHotKey(this.Handle, HOTKEY_ID_F8);
        _trayIcon.Visible = false;
        if (_memoriaxCheckTimer != null) {
            try {
                _memoriaxCheckTimer.Stop();
                _memoriaxCheckTimer.Dispose();
            } catch {}
        }
        if (_configWatcher != null) {
            try {
                _configWatcher.EnableRaisingEvents = false;
                _configWatcher.Dispose();
            } catch {}
        }
        foreach (var w in _transcriptWatchers) {
            try {
                w.EnableRaisingEvents = false;
                w.Dispose();
            } catch {}
        }
        _transcriptWatchers.Clear();
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e) {
        Log("OnFormClosed disparado: CloseReason=" + e.CloseReason);
        base.OnFormClosed(e);
    }

    private void StartIpcPipeServer() {
        Thread t = new Thread(() => {
            while (true) {
                try {
                    using (var pipe = new System.IO.Pipes.NamedPipeServerStream("AntigravityF9_Command", System.IO.Pipes.PipeDirection.In)) {
                        pipe.WaitForConnection();
                        using (var reader = new StreamReader(pipe, System.Text.Encoding.UTF8)) {
                            string cmd = reader.ReadLine();
                            if (!string.IsNullOrEmpty(cmd)) {
                                Log("Comando IPC Pipe recibido: " + cmd);
                                if (cmd.StartsWith("READ:", StringComparison.OrdinalIgnoreCase)) {
                                    string mode = cmd.Substring(5).Trim();
                                    this.BeginInvoke((Action)(() => TriggerReadMode(mode)));
                                } else if (cmd.Equals("STOP", StringComparison.OrdinalIgnoreCase)) {
                                    this.BeginInvoke((Action)(() => StopCurrentSpeech()));
                                } else if (cmd.StartsWith("GROK_ERROR:", StringComparison.OrdinalIgnoreCase) || cmd.StartsWith("GROQ_ERROR:", StringComparison.OrdinalIgnoreCase)) {
                                    string err = cmd.Substring(cmd.IndexOf(':') + 1).Trim();
                                    this.BeginInvoke((Action)(() => SetGrokErrorState(true, err)));
                                } else if (cmd.Equals("GROK_OK", StringComparison.OrdinalIgnoreCase) || cmd.Equals("GROQ_OK", StringComparison.OrdinalIgnoreCase)) {
                                    this.BeginInvoke((Action)(() => SetGrokErrorState(false, null)));
                                } else if (cmd.StartsWith("BEEP:", StringComparison.OrdinalIgnoreCase)) {
                                    string bType = cmd.Substring(5).Trim();
                                    ThreadPool.QueueUserWorkItem(_ => {
                                        int devId = WaveOutPlayer.ResolveOutputDevice();
                                        WaveOutPlayer.PlayBeepByName(bType, devId);
                                    });
                                }
                            }
                        }
                    }
                } catch (ThreadAbortException) {
                    break;
                } catch (Exception ex) {
                    Log("Error en IpcPipeServer: " + ex.Message);
                    Thread.Sleep(200);
                }
            }
        });
        t.IsBackground = true;
        t.Start();
    }

    private static bool SendCopyDataCommand(string cmd) {
        try {
            IntPtr hWnd = FindWindow(null, "AntigravityF9_ResidentService");
            if (hWnd != IntPtr.Zero) {
                byte[] bytes = System.Text.Encoding.Unicode.GetBytes(cmd + "\0");
                IntPtr pData = Marshal.AllocHGlobal(bytes.Length);
                try {
                    Marshal.Copy(bytes, 0, pData, bytes.Length);
                    COPYDATASTRUCT cds = new COPYDATASTRUCT();
                    cds.dwData = IntPtr.Zero;
                    cds.cbData = bytes.Length;
                    cds.lpData = pData;
                    SendMessage(hWnd, WM_COPYDATA, IntPtr.Zero, ref cds);
                    return true;
                } finally {
                    Marshal.FreeHGlobal(pData);
                }
            }
        } catch {}
        return false;
    }

    private static bool SendPipeCommand(string cmd) {
        try {
            using (var pipe = new System.IO.Pipes.NamedPipeClientStream(".", "AntigravityF9_Command", System.IO.Pipes.PipeDirection.Out)) {
                pipe.Connect(1000);
                using (var writer = new StreamWriter(pipe, System.Text.Encoding.UTF8)) {
                    writer.WriteLine(cmd);
                    writer.Flush();
                    return true;
                }
            }
        } catch {
            return false;
        }
    }

    private static bool SendCommand(string cmd) {
        if (SendCopyDataCommand(cmd)) return true;
        return SendPipeCommand(cmd);
    }

    [STAThread]
    public static void Main(string[] args) {
        string logFile = @"D:\PROYECTOS IA\TEXTOaVoz\f9-hotkey.log";
        try {
            // MODO 0: COMANDOS DE ESTADO GROK (xAI) (-GrokError <msg> o -GrokOk)
            if (args != null && args.Length >= 1) {
                if (args[0].Equals("-GrokError", StringComparison.OrdinalIgnoreCase) || args[0].Equals("-GroqError", StringComparison.OrdinalIgnoreCase)) {
                    string err = args.Length >= 2 ? args[1] : "Error en Grok (xAI) TTS";
                    SendCommand("GROK_ERROR:" + err);
                    return;
                }
                if (args[0].Equals("-GrokOk", StringComparison.OrdinalIgnoreCase) || args[0].Equals("-GroqOk", StringComparison.OrdinalIgnoreCase)) {
                    SendCommand("GROK_OK");
                    return;
                }
                if (args[0].Equals("-Beep", StringComparison.OrdinalIgnoreCase) && args.Length >= 2) {
                    if (!SendCommand("BEEP:" + args[1])) {
                        int devId = WaveOutPlayer.ResolveOutputDevice();
                        WaveOutPlayer.PlayBeepByName(args[1], devId);
                    }
                    return;
                }
            }

            // MODO 1: REPRODUCTOR NATIVO DE AUDIO LLAMADO POR SPEAK.PS1 (-Play <archivo.wav>)
            if (args != null && args.Length >= 2 && args[0].Equals("-Play", StringComparison.OrdinalIgnoreCase)) {
                WaveOutPlayer.PlayWav(args[1]);
                return;
            }

            // MODO 1B: COMANDO EXTERNO DE LECTURA (-ReadLast [mode] o -Read [mode] o -Stop)
            if (args != null && args.Length >= 1 && (args[0].Equals("-ReadLast", StringComparison.OrdinalIgnoreCase) || args[0].Equals("-Read", StringComparison.OrdinalIgnoreCase) || args[0].Equals("-Stop", StringComparison.OrdinalIgnoreCase))) {
                if (args[0].Equals("-Stop", StringComparison.OrdinalIgnoreCase)) {
                    SendCommand("STOP");
                    return;
                }
                string mode = args.Length >= 2 ? args[1] : "last";
                bool notified = SendCommand("READ:" + mode);
                if (!notified) {
                    ProcessStartInfo psi = new ProcessStartInfo();
                    psi.FileName = "powershell.exe";
                    psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"D:\\PROYECTOS IA\\TEXTOaVoz\\read-last.ps1\" -Mode \"" + mode + "\"";
                    psi.CreateNoWindow = true;
                    psi.UseShellExecute = false;
                    Process.Start(psi);
                }
                return;
            }

            // MODO 2: SERVICIO RESIDENTE SYSTEM TRAY & HOTKEYS
            Application.ThreadException += (s, ev) => {
                try { File.AppendAllText(logFile, "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "] ThreadException: " + ev.Exception.ToString() + "\n"); } catch {}
            };
            AppDomain.CurrentDomain.UnhandledException += (s, ev) => {
                try { File.AppendAllText(logFile, "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "] UnhandledException: " + ev.ExceptionObject.ToString() + "\n"); } catch {}
            };

            bool createdNew;
            using (var mutex = new Mutex(true, "AntigravityReaderHotkey_SingleInstance", out createdNew)) {
                if (!createdNew) {
                    File.AppendAllText(logFile, "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "] Instancia previa detectada por Mutex. Saliendo.\n");
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new AntigravityHotkeyService());
            }
        } catch (Exception ex) {
            try {
                File.AppendAllText(logFile, "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "] FATAL EXCEPTION en Main: " + ex.ToString() + "\n");
            } catch {}
        }
    }
}
