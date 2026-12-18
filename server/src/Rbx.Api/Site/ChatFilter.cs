using System.Text;
using System.Text.RegularExpressions;
namespace Rbx.Api.Site;

             
                                                                                                                                        
                                                                   
                                                                                                                       
              
public static class ChatFilter
{
    static readonly string[] Words =
    {
        "fuck", "shit", "bitch", "asshole", "bastard", "dick", "cock", "pussy", "cunt", "slut", "whore",
        "nigger", "nigga", "faggot", "retard", "rape", "porn", "nude", "nsfw", "sex", "dumbass", "motherfucker",
    };
    static readonly Regex Email = new(@"[A-Z0-9._%+-]+\s?(?:@|\(at\)|\[at\])\s?[A-Z0-9.-]+\s?(?:\.|\(dot\)|\[dot\])\s?[A-Z]{2,}", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex Phone = new(@"(?<!\d)(?:\+?\d[\s.\-()]*){9,15}(?!\d)", RegexOptions.Compiled);
    static readonly Regex Link = new(@"(?:https?://|www\.)\S+|\b[a-z0-9-]+\.(?:com|net|org|io|gg|me|xyz|ru|tk)\b\S*", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    static char Leet(char c) => c switch { '0' => 'o', '1' => 'i', '!' => 'i', '3' => 'e', '4' => 'a', '@' => 'a', '$' => 's', '5' => 's', '7' => 't', '+' => 't', _ => char.ToLowerInvariant(c) };

    public static string Apply(string text, IEnumerable<string>? extra = null)
    {
        text = Email.Replace(text, m => new string('#', m.Length));
        text = Link.Replace(text, m => new string('#', m.Length));
        text = Phone.Replace(text, m => new string('#', m.Length));
        var terms = extra is null ? Words : Words.Concat(extra.Select(Squash)).Where(x => x.Length > 0).Distinct().ToArray();
                                                                                                                      
        var idx = new List<int>(); var s2 = new StringBuilder(); char prev = '\0';
        for (var i = 0; i < text.Length; i++)
        {
            var c = Leet(text[i]);
            if (!char.IsLetter(c)) continue;
            if (c == prev) continue;
            s2.Append(c); idx.Add(i); prev = c;
        }
        var flat = s2.ToString(); var chars = text.ToCharArray();
        foreach (var raw in terms)
        {
            var w = Squash(raw);
            for (var at = flat.IndexOf(w, StringComparison.Ordinal); at >= 0; at = flat.IndexOf(w, at + w.Length, StringComparison.Ordinal))
            {
                                                                                                                    
                if (w.Length <= 4 && !WholeWord(text, idx[at], idx[at + w.Length - 1])) continue;
                for (var i = idx[at]; i <= idx[at + w.Length - 1]; i++) if (char.IsLetterOrDigit(chars[i]) || "@$!+".Contains(chars[i])) chars[i] = '#';
            }
        }
        return new string(chars);
    }

    static string Squash(string s)
    {
        var sb = new StringBuilder(); char prev = '\0';
        foreach (var ch in s) { var c = Leet(ch); if (!char.IsLetter(c) || c == prev) continue; sb.Append(c); prev = c; }
        return sb.ToString();
    }

    static bool WholeWord(string t, int a, int b) =>
        (a == 0 || !char.IsLetter(t[a - 1])) && (b == t.Length - 1 || !char.IsLetter(t[b + 1]));
}
