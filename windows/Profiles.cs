using System;
using System.Text.RegularExpressions;

enum Profile { Verbatim, Clean, Developer }

static class Profiles {
    static readonly string[,] Vocabulary = {
        {@"git\s*hub", "GitHub"}, {@"type\s*script", "TypeScript"},
        {@"java\s*script", "JavaScript"}, {@"v\s*s\s*code", "VS Code"},
        {@"w\s*s\s*l\s*2", "WSL2"}, {@"w\s*s\s*l", "WSL"},
        {@"chat\s*g\s*p\s*t", "ChatGPT"}, {@"use\s+effect", "useEffect"},
        {@"node\s*(?:dot\s*|\.\s*)j\s*s", "Node.js"},
        {@"a\s*p\s*i", "API"}, {@"j\s*s\s*o\s*n", "JSON"}
    };

    public static string Apply(string raw, Profile profile) {
        // No control sequences or implicit Enter, including in terminal windows.
        string s = Regex.Replace(raw, @"[\s\p{Cc}]+", " ").Trim();
        if (profile == Profile.Verbatim || s.Length == 0) return s;

        s = Regex.Replace(s, @"\b(?:um+|uh+)\b[ ,]*", "", RegexOptions.IgnoreCase).Trim();
        s = Regex.Replace(s, @"\s+([.,!?])", "$1");
        if (s.Length == 0) return s;
        s = Char.ToUpperInvariant(s[0]) + s.Substring(1);
        if (profile == Profile.Developer) {
            for (int i = 0; i < Vocabulary.GetLength(0); i++)
                s = Regex.Replace(s, @"\b" + Vocabulary[i,0] + @"\b", Vocabulary[i,1],
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
        if (Char.IsLetterOrDigit(s[s.Length-1])) s += ".";
        return s;
    }
}
