using System;

namespace Echokraut.Helper.Functional;

public static class PcmDuration
{
    public static TimeSpan? FromBytes(long bytes, int sampleRate, int channels, int bitsPerSample)
    {
        if (bytes <= 0 || sampleRate <= 0 || channels <= 0 || bitsPerSample <= 0) return null;
        long bytesPerSecond = (long)sampleRate * channels * Math.Max(1, bitsPerSample / 8);
        return TimeSpan.FromSeconds(bytes / (double)bytesPerSecond);
    }
}
