using System.Text.RegularExpressions;

namespace Rigsight.Core.Parts;

/// <summary>
/// A CPU's or GPU's name as short as people say it ("Ryzen 7 5700X3D", "RTX 3080 Ti"), for a tab's small print. Only words
/// that never tell two parts apart are left out; a name this doesn't know stays whole.
/// </summary>
public static class PartShort
{
    public static string Of(string? name)
    {
        string s = (name ?? "").Trim();
        if (s is "" or "CPU" or "GPU") return "";
        s = Regex.Replace(s, @"\((R|TM|C)\)|[®™]", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\s+@\s.*$", "");
        s = Regex.Replace(s, @"\s+\d+-Core Processor.*$|\s+(CPU|Processor)$", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\s{2,}", " ").Trim();
        // The maker goes where what follows names the part by itself: "Core i7", "RX 580", "RTX 3080 Ti".
        s = Regex.Replace(s, @"^NVIDIA GeForce (?=(RTX|GTX|GT|MX)\d*\b)", "");
        s = Regex.Replace(s, @"^NVIDIA (?=\S)", "");
        s = Regex.Replace(s, @"^AMD Radeon (?=(RX|Pro|VII|R\d)\b)", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"^AMD (?=\S)", "");
        s = Regex.Replace(s, @"^Intel (?=(Core|Xeon|Pentium|Celeron|Arc|Atom)\b)", "");
        return s;
    }
}
