using System;
using System.IO;
using System.Media;
using System.Threading;

public class TestSoundPlayer {
    public static void Main() {
        // Create a 5-second dummy WAV with low 440Hz beep in memory
        int sampleRate = 22050;
        int durationSec = 10;
        int numSamples = sampleRate * durationSec;
        short[] samples = new short[numSamples];
        for (int i = 0; i < numSamples; i++) {
            // very quiet tone so it doesn't blast ears (amplitude 500 out of 32767)
            samples[i] = (short)(500 * Math.Sin(2 * Math.PI * 440 * i / sampleRate));
        }
        
        byte[] wavBytes;
        using (var ms = new MemoryStream())
        using (var bw = new BinaryWriter(ms)) {
            bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
            bw.Write(36 + numSamples * 2);
            bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
            bw.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
            bw.Write(16);
            bw.Write((short)1); // PCM
            bw.Write((short)1); // Mono
            bw.Write(sampleRate);
            bw.Write(sampleRate * 2);
            bw.Write((short)2);
            bw.Write((short)16);
            bw.Write(System.Text.Encoding.ASCII.GetBytes("data"));
            bw.Write(numSamples * 2);
            for (int i = 0; i < numSamples; i++) {
                bw.Write(samples[i]);
            }
            wavBytes = ms.ToArray();
        }
        
        string tmpWav = Path.Combine(Path.GetTempPath(), "test_sp.wav");
        File.WriteAllBytes(tmpWav, wavBytes);
        
        Console.WriteLine("Playing via SoundPlayer for 10 seconds. PID=" + System.Diagnostics.Process.GetCurrentProcess().Id);
        using (var sp = new SoundPlayer(tmpWav)) {
            sp.PlaySync();
        }
        File.Delete(tmpWav);
    }
}