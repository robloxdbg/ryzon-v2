using System.Text;
using System.Text.RegularExpressions;

namespace RyzonRCC.Protocol;

             
                                                                                                                         
                                                                                                                      
                                                                                                 
              
public static class ChatFilter
{
    static readonly string AllowedLinkHost = Environment.GetEnvironmentVariable("RCC_ALLOWED_LINK_HOST") ?? "";
                                                                                                             
    static readonly string[] Words =
    [
        "ass", "asses", "arse", "anal", "anus", "bitch", "bitches", "bitchy", "bastard", "bollocks", "boob", "boobs", "booty",
        "butthole", "clit", "cock", "cocks", "cum", "cumming", "cunt", "cunts", "damn", "dick", "dicks", "dildo", "dyke",
        "fag", "fags", "faggot", "fap", "fuck", "fucks", "fucked", "fucker", "fuckers", "fucking", "fuk", "fck", "fk", "fcking",
        "hoe", "hoes", "horny", "jizz", "kys", "milf", "nazi", "nigga", "niggas", "nigger", "niggers", "nude", "nudes",
        "orgasm", "penis", "porn", "porno", "prick", "pussy", "pussies", "rape", "raped", "rapist", "retard", "retarded",
        "semen", "sex", "sexy", "shit", "shits", "shitty", "slut", "sluts", "stfu", "tit", "tits", "titties", "twat",
        "vagina", "wank", "wanker", "whore", "whores", "wtf", "bullshit", "dumbass", "jackass", "asshole", "assholes",
        "motherfucker", "motherfucking", "dickhead", "kike", "chink", "spic", "tranny", "coon", "beaner", "wetback",
    ];

                                                                            
    static readonly string[] Stems = ["fuck", "nigg", "faggot", "whore", "pussy", "dildo", "porn", "retard", "motherf"];

    static readonly HashSet<string> WordSet = new(Words, StringComparer.Ordinal);
    static readonly Regex Link = new(@"(https?://\S+|www\.\S+|\b[\w-]+\.(com|net|org|gg|io|xyz|ru|tk|me|co|wtf|link|ly)(/\S*)?\b|discord\s*\.?\s*gg\S*)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static string Apply(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var mask = new bool[text.Length];
        foreach (Match m in Link.Matches(text)) if (AllowedLinkHost.Length == 0 || !m.Value.Contains(AllowedLinkHost, StringComparison.OrdinalIgnoreCase)) for (int i = m.Index; i < m.Index + m.Length; i++) mask[i] = true;

                                                                              
        var norm = new StringBuilder(text.Length);
        var at = new List<int>(text.Length);
        var wordStart = new List<bool>(text.Length);                                                     
        bool gap = true;
        for (int i = 0; i < text.Length; i++)
        {
            char c = Fold(text[i]);
            if (c == '\0') { if (char.IsWhiteSpace(text[i])) gap = true; continue; }
            norm.Append(c); at.Add(i); wordStart.Add(gap); gap = false;
        }
        string s = norm.ToString();

                                                                                                 
        var sq = new StringBuilder(); var spanStart = new List<int>(); var spanEnd = new List<int>(); var sqWordStart = new List<bool>();
        for (int i = 0; i < s.Length; i++)
        {
            if (sq.Length > 0 && s[i] == sq[^1] && !wordStart[i]) { spanEnd[^1] = i; continue; }
            sq.Append(s[i]); spanStart.Add(i); spanEnd.Add(i); sqWordStart.Add(wordStart[i]);
        }
        string q = sq.ToString();

        void Hide(int from, int to) { for (int k = spanStart[from]; k <= spanEnd[to]; k++) for (int o = at[k]; o <= at[k]; o++) mask[o] = true; }

                                                                                         
        foreach (var stem in Stems)
            for (int p = q.IndexOf(stem, StringComparison.Ordinal); p >= 0; p = q.IndexOf(stem, p + 1, StringComparison.Ordinal))
                Hide(p, p + stem.Length - 1);
        for (int a = 0; a < q.Length; a++)
        {
            if (!sqWordStart[a]) continue;
            int b = a;
            while (b + 1 < q.Length && !sqWordStart[b + 1]) b++;
                                                                                                              
            if (WordSet.Contains(q[a..(b + 1)]) || WordSet.Contains(s[spanStart[a]..(spanEnd[b] + 1)])) Hide(a, b);
            else if (b == a)
            {
                int e = a;
                var letters = new StringBuilder();
                while (e < q.Length && (e == a || sqWordStart[e]) && IsSingle(e)) { letters.Append(q[e]); e++; if (letters.Length >= 3 && WordSet.Contains(letters.ToString())) Hide(a, e - 1); }
            }
        }

        bool IsSingle(int i) => i + 1 >= q.Length || sqWordStart[i + 1];

        var outText = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++) outText.Append(mask[i] && !char.IsWhiteSpace(text[i]) ? '#' : text[i]);
        return outText.ToString();
    }

                                                                                                                                
    static char Fold(char c) => char.ToLowerInvariant(c) switch
    {
        >= 'a' and <= 'z' and var l => l,
        '0' => 'o', '1' or '!' or '|' => 'i', '3' => 'e', '4' or '@' => 'a', '5' or '$' => 's', '7' => 't', '8' => 'b', '9' => 'g',
        _ => '\0',
    };
}
