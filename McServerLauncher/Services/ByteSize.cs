using System.Globalization;
using McServerLauncher.Localization;

namespace McServerLauncher.Services;

/// <summary>A size on disk as a person reads it: "812 KB", "3.4 MB", "1.2 GB".</summary>
/// <remarks>
/// Three view models each had their own, with different thresholds and different units (one had no
/// GB, one no bytes, one wrote "3.0 MB"). Powers of 1024, the way the file manager shows them. Line
/// speeds are another matter — they are decimal, like the Mb/s beside them — and keep their own.
/// </remarks>
public static class ByteSize
{
    /// <summary>
    /// A number of megabytes, already worked out, in the language's unit ("512 MB", "512 Mo").
    /// </summary>
    public static string Megabytes(double mb, string format = "0") =>
        Localizer.Format("Unit_MbFmt", mb.ToString(format, CultureInfo.CurrentCulture));

    public static string Format(long bytes)
    {
        const double Kb = 1024, Mb = Kb * 1024, Gb = Mb * 1024;
        // The unit is translated too: French writes octets (o, Ko, Mo, Go).
        return bytes switch
        {
            < 1024 => Localizer.Format("Unit_BytesFmt", bytes.ToString(CultureInfo.CurrentCulture)),
            < 1024 * 1024 => Localizer.Format("Unit_KbFmt",
                (bytes / Kb).ToString("0.#", CultureInfo.CurrentCulture)),
            < 1024L * 1024 * 1024 => Megabytes(bytes / Mb, "0.#"),
            _ => Localizer.Format("Unit_GbFmt", (bytes / Gb).ToString("0.#", CultureInfo.CurrentCulture)),
        };
    }
}
