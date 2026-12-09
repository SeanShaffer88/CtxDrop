namespace CtxDrop.Core;

/// <summary>The plan for one video fit: the bitrates (bits per second) a two-pass encode
/// spends on the picture and the sound, against the byte limit they were planned for.</summary>
public sealed record VideoFitPlan(long VideoBitrate, long AudioBitrate, long LimitBytes);

/// <summary>
/// The math behind "shrink a video to a set size": a two-pass encode hits a byte
/// target by holding a fixed bitrate, so the whole plan is arithmetic done before
/// FFmpeg starts. The budget takes the size limit, holds back a safety share for
/// rate-control wobble, pays the sound track and a container allowance, and gives
/// what is left to the picture across the clip's duration. Under a sane picture
/// floor the copy would be unwatchable mush, so the plan comes back null and the
/// caller skips with the reason. The math is pure: tests prove it without a window
/// or a real encoder, the same shape as <see cref="ImageFit"/>.
/// </summary>
public static class VideoFit
{
    /// <summary>The share of the limit held back for rate-control wobble: a two-pass
    /// encode lands close to its target, not on it.</summary>
    public const double SafetyFactor = 0.97;

    /// <summary>The sound budget when the clip has a track: AAC at 128 kbps, the
    /// rate the house audio settings use for a stereo track in a small file.</summary>
    public const long AudioBitrate = 128_000;

    /// <summary>The roughest picture the plan will accept, in bits per second.
    /// Under this the copy is mush, so the file cannot fit instead.</summary>
    public const long MinVideoBitrate = 100_000;

    /// <summary>The share of the budget the MP4 container itself may eat
    /// (headers, index, the fast-start copy of both).</summary>
    public const double ContainerShare = 0.01;

    /// <param name="durationSeconds">The clip's length from the probe.</param>
    /// <param name="hasAudio">Whether the clip carries a sound track to pay for.</param>
    /// <param name="limitBytes">The size limit the copy must stay under.</param>
    /// <returns>The plan, or null when no watchable copy fits under the limit
    /// (including a clip whose length cannot be told).</returns>
    public static VideoFitPlan? Plan(double durationSeconds, bool hasAudio, long limitBytes)
    {
        if (durationSeconds <= 0 || limitBytes <= 0) return null;
        double totalBits = limitBytes * 8.0 * SafetyFactor;
        long audioBitrate = hasAudio ? AudioBitrate : 0;
        double videoBits = totalBits * (1 - ContainerShare) - audioBitrate * durationSeconds;
        long videoBitrate = (long)(videoBits / durationSeconds);
        return videoBitrate < MinVideoBitrate ? null : new VideoFitPlan(videoBitrate, audioBitrate, limitBytes);
    }
}
