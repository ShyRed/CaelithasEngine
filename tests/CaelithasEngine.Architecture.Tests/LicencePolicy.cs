namespace CaelithasEngine.Architecture.Tests;

/// <summary>
/// Which licences shipped code and Assets may carry (ADR 0022, docs/design/assets.md "Provenance and licences"). Each
/// licence must let a game ship commercially as a binary, with at most a notice to show.
/// </summary>
internal static class LicencePolicy
{
    // SPDX ids allowed for code in any package, and for the notices of the code it redistributes.
    private static readonly HashSet<string> Code = new(StringComparer.Ordinal)
    {
        "MIT", "MIT-0", "MIT-Khronos-old", "BSD-2-Clause", "BSD-3-Clause", "Zlib", "Apache-2.0", "BSL-1.0", "ISC",
        "Unlicense", "CC0-1.0", "libpng-2.0", "HPND", "HPND-sell-variant", "NCSA",

        // Text, not code: specification and reference-page text the bindings reproduce as documentation.
        "CC-BY-4.0",

        // The BRUTAL License v1.0: MIT plus a credit, the splash and NOTICE.txt (ADR 0001).
        "LicenseRef-BRUTAL-1.0",

        // Permissive notices with no SPDX id, read in full in the BRUTAL packages' LICENSES files: HIDAPI's original
        // licence (ADR 0020), the XSETTINGS notice, the Khronos specification copyright (use and reproduce for any
        // purpose), NVIDIA's glslang preprocessor terms, JsonCpp (public domain or MIT), the Mersenne Twister and
        // DR_SHA1 notices, and PFFFT's BSD-style terms.
        "LicenseRef-HIDAPI", "LicenseRef-XSettings", "LicenseRef-KhronosSpecCopyright",
        "LicenseRef-NVIDIA-glslang-preprocessor", "LicenseRef-JsonCpp", "LicenseRef-MT19937", "LicenseRef-DR-SHA1",
        "LicenseRef-PFFFT",

        // FDLIBM's notice (free use, copy, modification and distribution if the notice is kept): Core's DetMath.
        "SunPro",
    };

    // Exceptions that make an otherwise disallowed licence acceptable, by the licence they modify.
    private static readonly Dictionary<string, string> Exceptions = new(StringComparer.Ordinal)
    {
        ["LLVM-exception"] = "Apache-2.0",

        // Bison's exception lets the generated parser in glslang ship under any terms.
        ["Bison-exception-2.2"] = "GPL-3.0-or-later",
    };

    // The Library GPL, only for a library loaded as its own shared file the player can replace (ADR 0008).
    private static readonly HashSet<string> DynamicOnly = new(StringComparer.Ordinal) { "LGPL-2.0-or-later", "LGPL-2.1-or-later" };

    // Assets (assets.md): own work and permissive licences, OFL for fonts only (ADR 0021), BRUTAL's for its logo.
    private static readonly HashSet<string> Assets = new(StringComparer.Ordinal)
    {
        "MIT", "CC0-1.0", "CC-BY-3.0", "CC-BY-4.0", "BSD-2-Clause", "BSD-3-Clause", "Zlib",
    };

    /// <summary>Why a Credits entry's licence expression is not allowed, or null when it is.</summary>
    public static string? CheckCode(string expression, bool dynamicLibrary)
    {
        var problems = new List<string>();
        var tokens = Tokens(expression);
        for (var i = 0; i < tokens.Count; i++)
        {
            var id = tokens[i];
            if (id is "AND" or "OR" or "WITH")
            {
                continue;
            }

            var withException = i + 2 < tokens.Count && tokens[i + 1] == "WITH" ? tokens[i + 2] : null;
            if (i > 0 && tokens[i - 1] == "WITH")
            {
                if (!Exceptions.ContainsKey(id))
                {
                    problems.Add($"exception {id} is not allowed");
                }

                continue;
            }

            if (Code.Contains(id))
            {
                continue;
            }

            if (DynamicOnly.Contains(id))
            {
                if (!dynamicLibrary)
                {
                    problems.Add($"{id} is allowed only for a library the game loads as its own file (\"dynamicLibrary\": true)");
                }

                continue;
            }

            if (withException is not null && Exceptions.TryGetValue(withException, out var modifies) && modifies == id)
            {
                continue;
            }

            problems.Add($"{id} is not on the allowed list");
        }

        return problems.Count == 0 ? null : string.Join("; ", problems);
    }

    /// <summary>Why an Asset's licence is not allowed for its kind, or null when it is.</summary>
    public static string? CheckAsset(string licence, string kind, bool isLicenceOfFont, bool isLicenceOfLogo) => licence switch
    {
        _ when Assets.Contains(licence) => null,
        "OFL-1.1" when kind == "font" || (kind == "licence" && isLicenceOfFont) => null,
        "OFL-1.1" => "OFL-1.1 is allowed for fonts and their licence files only (ADR 0021)",
        "LicenseRef-BRUTAL-1.0" when kind == "logo" || (kind == "licence" && isLicenceOfLogo) => null,
        "LicenseRef-BRUTAL-1.0" => "the BRUTAL License covers BRUTAL's own logo and notice only",
        _ => $"{licence} is not on the allowed list for Assets",
    };

    private static List<string> Tokens(string expression) =>
        [.. expression.Replace("(", " ", StringComparison.Ordinal).Replace(")", " ", StringComparison.Ordinal)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)];
}
