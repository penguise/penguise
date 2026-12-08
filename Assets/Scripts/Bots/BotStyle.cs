using System.Collections.Generic;
using System.Text;
using UnityEngine;

// How an LLM player types, so its messages look like a person's (user requirement: nobody can tell a bot).
// Mixed on purpose: each bot gets one habit for the whole match (people keep theirs), told to the model in the
// prompt (the model does register well: slang, shortening, punctuation) and enforced in code where a rule is
// mechanical (no Turkish letters, lowercase). Slips of the finger come from code only, at a low rate per
// message: asked for typos, models overdo them or make them look staged.
public sealed class BotStyle
{
    public readonly string Name;
    public readonly string Prompt;        // the habit, as told to the model
    public readonly bool Ascii;          // ı→i, ş→s, ğ→g, ü→u, ö→o, ç→c (Turkish only)
    public readonly bool Lowercase;      // everything lowercase, no full stop at the end
    public readonly float TypoChance;    // chance that one word of a message has a slip
    public readonly float FixChance;     // chance that a slip is corrected in a follow-up "*word"

    private BotStyle(string name, string prompt, bool ascii, bool lowercase, float typo, float fix)
    {
        Name = name;
        Prompt = prompt;
        Ascii = ascii;
        Lowercase = lowercase;
        TypoChance = typo;
        FixChance = fix;
    }

    private static readonly BotStyle Neat = new BotStyle("neat",
        "You write fairly neatly: real words, proper letters and punctuation, still short and casual.", false, false, 0.04f, 0.5f);
    private static readonly BotStyle NoTurkishLetters = new BotStyle("no Turkish letters",
        "You type without Turkish letters, like on an English keyboard (i for ı, s for ş, g for ğ, u for ü, o for ö, c for ç).", true, false, 0.12f, 0.2f);
    private static readonly BotStyle Lower = new BotStyle("lowercase",
        "You type all lowercase and hardly use punctuation (no full stops, few commas).", false, true, 0.12f, 0.2f);
    private static readonly BotStyle ShortTurkish = new BotStyle("texting",
        "You shorten words like in texting (bi, bişi, tmm, diyo, napıyon, nbr, yani yerine yni) and skip punctuation.", false, true, 0.15f, 0.15f);
    private static readonly BotStyle ShortEnglish = new BotStyle("texting",
        "You shorten words like in texting (u, ur, idk, rn, tbh, prob) and skip punctuation.", false, true, 0.15f, 0.15f);
    private static readonly BotStyle Hasty = new BotStyle("hasty",
        "You type fast and sloppy: lowercase, now and then a missing word or an unfinished thought.", false, true, 0.2f, 0.3f);

    // One habit per bot, all different while there are enough.
    public static List<BotStyle> Deal(int count, bool turkish)
    {
        var pool = turkish
            ? new List<BotStyle> { Neat, NoTurkishLetters, Lower, ShortTurkish, Hasty }
            : new List<BotStyle> { Neat, Lower, ShortEnglish, Hasty };
        var dealt = new List<BotStyle>(count);
        var bag = new List<BotStyle>();
        for (int i = 0; i < count; i++)
        {
            if (bag.Count == 0)
                bag.AddRange(pool);
            int pick = Random.Range(0, bag.Count);
            dealt.Add(bag[pick]);
            bag.RemoveAt(pick);
        }
        return dealt;
    }

    // The message as this bot sends it, plus a correction ("*word") to send a moment later, or null.
    public string Apply(string text, bool turkish, out string fix)
    {
        fix = null;
        if (string.IsNullOrWhiteSpace(text))
            return text;
        if (Ascii && turkish)
            text = AsciiTurkish(text);
        if (Lowercase)
        {
            text = LowerTurkish(text, turkish).TrimEnd();
            if (text.EndsWith(".") && !text.EndsWith(".."))
                text = text.Substring(0, text.Length - 1);
        }
        if (Random.value < TypoChance && TrySlip(text, turkish, out string slipped, out string word))
        {
            text = slipped;
            if (Random.value < FixChance)
                fix = "*" + word;
        }
        return text;
    }

    private static string AsciiTurkish(string text)
    {
        var map = new Dictionary<char, char>
        {
            ['ı'] = 'i', ['İ'] = 'I', ['ş'] = 's', ['Ş'] = 'S', ['ğ'] = 'g', ['Ğ'] = 'G',
            ['ü'] = 'u', ['Ü'] = 'U', ['ö'] = 'o', ['Ö'] = 'O', ['ç'] = 'c', ['Ç'] = 'C',
        };
        var result = new StringBuilder(text.Length);
        foreach (char c in text)
            result.Append(map.TryGetValue(c, out char plain) ? plain : c);
        return result.ToString();
    }

    // Turkish casing without a culture (WebGL builds may lack culture data): I→ı, İ→i.
    private static string LowerTurkish(string text, bool turkish) =>
        turkish ? text.Replace('I', 'ı').Replace('İ', 'i').ToLowerInvariant() : text.ToLowerInvariant();

    private static readonly string[] TurkishRows = { "qwertyuıopğü", "asdfghjklşi", "zxcvbnmöç" };
    private static readonly string[] EnglishRows = { "qwertyuiop", "asdfghjkl", "zxcvbnm" };

    // One slip in one word of at least 4 letters: a neighbouring key, a dropped letter, two letters swapped
    // or a letter doubled. `word` is the word as it was meant.
    private static bool TrySlip(string text, bool turkish, out string slipped, out string word)
    {
        slipped = text;
        word = null;
        var words = new List<(int Start, int Length)>();
        for (int i = 0; i < text.Length;)
        {
            if (!char.IsLetter(text[i]))
            {
                i++;
                continue;
            }
            int start = i;
            while (i < text.Length && char.IsLetter(text[i]))
                i++;
            if (i - start >= 4)
                words.Add((start, i - start));
        }
        if (words.Count == 0)
            return false;
        var (from, length) = words[Random.Range(0, words.Count)];
        word = text.Substring(from, length);
        var chars = new StringBuilder(word);
        // Never the first letter: people rarely miss that one.
        int at = Random.Range(1, length - 1);
        switch (Random.Range(0, 4))
        {
            case 0:
                char next = Neighbour(chars[at], turkish);
                if (next == '\0')
                    goto case 1;
                chars[at] = next;
                break;
            case 1:
                chars.Remove(at, 1);
                break;
            case 2:
                (chars[at], chars[at + 1]) = (chars[at + 1], chars[at]);
                break;
            default:
                chars.Insert(at, chars[at]);
                break;
        }
        string changed = chars.ToString();
        if (changed == word)
            return false;
        slipped = text.Substring(0, from) + changed + text.Substring(from + length);
        return true;
    }

    private static char Neighbour(char c, bool turkish)
    {
        bool upper = char.IsUpper(c);
        char lower = LowerTurkish(c.ToString(), turkish)[0];
        foreach (string row in turkish ? TurkishRows : EnglishRows)
        {
            int i = row.IndexOf(lower);
            if (i < 0)
                continue;
            int j = i == 0 ? 1 : i == row.Length - 1 ? i - 1 : i + (Random.value < 0.5f ? -1 : 1);
            char n = row[j];
            return upper ? char.ToUpperInvariant(n) : n;
        }
        return '\0';
    }
}
