using ImageMagick;
using ImageMagick.Configuration;
using WheelConvt.Core.Conversion;

namespace WheelConvt.Engines.Images;

/// <summary>
/// One-time, process-wide ImageMagick setup: a deny-by-default security policy and resource limits.
/// Must run before any image is touched (every converter call goes through <see cref="EnsureInitialized"/>).
/// </summary>
internal static class MagickSetup
{
    /// <summary>
    /// Deny every coder, delegate, indirect path and module except the formats we need.
    /// Notably blocked: HTTP/HTTPS/FTP/URL fetchers, MSL, MVG, MSVG (internal SVG renderer), TEXT,
    /// EPHEMERAL, SVG (would try the external Inkscape delegate first; we read SVG through RSVG,
    /// i.e. librsvg, directly), and PDF/PS/EPS/XPS (Ghostscript bridge — never load a Ghostscript the
    /// user has installed). "Last matching policy wins", so the allowlist comes after the deny.
    /// </summary>
    internal const string Policy = """
        <policymap>
          <policy domain="delegate" rights="none" pattern="*" />
          <policy domain="coder" rights="none" pattern="*" />
          <policy domain="coder" rights="read | write" pattern="{JPEG,JPG,PNG,PNG8,PNG24,PNG32,PNG48,PNG64,WEBP,TIFF,TIF,TIFF64,AVIF}" />
          <policy domain="coder" rights="read" pattern="{HEIC,HEIF,RSVG,BMP,BMP2,BMP3}" />
          <policy domain="path" rights="none" pattern="@*" />
          <policy domain="path" rights="none" pattern="-" />
          <policy domain="path" rights="none" pattern="|*" />
        </policymap>
        """;

    private static readonly object Gate = new();
    private static bool _initialized;

    public static void EnsureInitialized()
    {
        lock (Gate)
        {
            if (_initialized)
            {
                return;
            }

            var config = ConfigurationFiles.Default;
            config.Policy.Data = Policy;
            MagickNET.Initialize(config);

            // GPU kernels would write a cache into the user profile; we don't need them.
            OpenCL.IsEnabled = false;

            var limits = ConversionLimits.Default;
            ResourceLimits.Width = (ulong)limits.MaxSide;
            ResourceLimits.Height = (ulong)limits.MaxSide;
            ResourceLimits.Area = (ulong)limits.MaxPixels;
            ResourceLimits.ListLength = (ulong)limits.MaxPages;
            // Keep at most 512 MB of pixel cache on the heap; larger images spill to memory-mapped
            // files in the sandbox's own temp folder, which do not count against the worker's
            // committed-memory cap. Measured: 100 MP JPG->WebP peaks at ~1.5 GB instead of ~2.1 GB.
            ResourceLimits.Memory = 512UL * 1024 * 1024;
            ResourceLimits.MaxMemoryRequest = 1024UL * 1024 * 1024;
            ResourceLimits.Disk = 8UL * 1024 * 1024 * 1024;

            // No ResourceLimits.Time: ImageMagick measures it from process start, which would break a
            // long-lived worker. Wall-clock limits are enforced by the worker sandbox instead.
            _initialized = true;
        }
    }
}
