using System.Text;
using System.Text.RegularExpressions;

namespace CodeBridge.Core;

/// <summary>
/// Extracts a one-time verification code from an SMS body.
/// The parser is deliberately conservative: a message without a recognizable
/// verification keyword never produces a code.
/// </summary>
public static class CodeParser
{
    private static readonly Regex ChineseKeywordRegex = new(
        @"验证码|校验码|动态码|动态密码|确认码|安全码|短信密码|登录码|登录密码|一次性密码|一次性口令|激活码|校验码|认证码|口令",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // English keywords. "code" etc. must stand alone; "decode" must not match.
    private static readonly Regex EnglishKeywordRegex = new(
        @"(?<![A-Za-z])(?:verification(?:\s+code)?|verify|security(?:\s+code)?|login(?:\s+code)?|log[- ]in(?:\s+code)?|sign[- ]?in(?:\s+code)?|one[- ]?time(?:\s+(?:password|passcode|code))?|passcode|otp|2fa|auth(?:entication)?(?:\s+code)?|confirm(?:ation)?(?:\s+code)?|code|pin)(?![A-Za-z])",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // "G-739201" style prefix. Capture only the digits; the letter prefix is a label.
    private static readonly Regex PrefixedCodeRegex = new(
        @"(?<![A-Za-z0-9])([A-Za-z]{1,3})[-–—](\d{4,8})(?!\d)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // "123-456", "902 113", "12 34 56" style codes. Separators are removed.
    private static readonly Regex SplitNumericRegex = new(
        @"(?<![\d$€£¥￥.,:/-])(\d{2,4})[-–— ](\d{2,4})(?:[-–— ](\d{2,4}))?(?!\d|[%]|[.,]\d|:\d|/\d)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // Plain 4 to 8 digit codes, including a code ending a sentence with a full stop.
    private static readonly Regex PlainNumericRegex = new(
        @"(?<![\d$€£¥￥.,:/-])(\d{4,8})(?!\d|[%]|[.,]\d|:\d|/\d)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // Codes mixing letters and digits, e.g. A7K2Q9. At least two digits and two
    // letters are required so tokens such as "FA+9qCX9VSu" are not split apart.
    private static readonly Regex AlphaNumericRegex = new(
        @"(?<![A-Za-z0-9+])(?=[A-Za-z0-9]{4,8}(?![A-Za-z0-9+]))(?=[A-Za-z0-9]*\d[A-Za-z0-9]*\d)(?=[A-Za-z0-9]*[A-Za-z][A-Za-z0-9]*[A-Za-z])[A-Za-z0-9]{4,8}(?![A-Za-z0-9+])",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // English "code" is generic; these phrases are not verification messages.
    private static readonly Regex NonVerificationCodePhrase = new(
        @"\b(?:promo|coupon|discount|referral|gift|redeem|voucher|invite|invitation|offer|sale|zip|postal|area|country|error|status|qr|source|sort|street|dial|unlock|abuse|malware|tracking|tax|dress|genetic|machine|bar|cheat)\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex DateLikeRegex = new(
        @"(?:19|20)\d{2}[-/.年]\d{1,2}[-/.月]\d{1,2}日?",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private enum CandidateKind
    {
        Prefixed,
        SplitNumeric,
        PlainNumeric,
        AlphaNumeric,
    }

    private readonly record struct KeywordSpan(int Start, int End);

    private readonly record struct Candidate(
        string Code,
        int Start,
        int End,
        CandidateKind Kind,
        int KeywordGap,
        bool AfterKeyword,
        int Score);

    /// <summary>Returns the most likely verification code, or null.</summary>
    public static string? Extract(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return null;
        }

        if (message.Length > 4000)
        {
            message = message[..4000];
        }

        var text = Normalize(message);
        var keywords = FindKeywords(text);
        if (keywords.Count == 0)
        {
            return null;
        }

        var candidates = new List<Candidate>();

        var prefixedSpans = new List<(int Start, int End)>();
        foreach (Match match in PrefixedCodeRegex.Matches(text))
        {
            prefixedSpans.Add((match.Index, match.Index + match.Length));
            TryAdd(candidates, keywords, text, match.Groups[2].Value, match.Index, match.Index + match.Length,
                CandidateKind.Prefixed);
        }

        var splitSpans = new List<(int Start, int End)>();
        foreach (Match match in SplitNumericRegex.Matches(text))
        {
            var digits = DigitsOf(match);
            if (digits.Length is < 4 or > 8)
            {
                continue;
            }

            if (LooksLikeDate(text, match, digits))
            {
                continue;
            }

            splitSpans.Add((match.Index, match.Index + match.Length));
            TryAdd(candidates, keywords, text, digits, match.Index, match.Index + match.Length,
                CandidateKind.SplitNumeric);
        }

        var alphaSpans = new List<(int Start, int End)>();
        foreach (Match match in AlphaNumericRegex.Matches(text))
        {
            // Prefixed codes contain a hyphen and never reach this pattern, but a
            // numeric code embedded in a longer alphanumeric token would. Those are
            // protected spans, so plain numeric scanning cannot pull them out.
            if (OverlapsAny(prefixedSpans, match.Index, match.Index + match.Length) ||
                OverlapsAny(splitSpans, match.Index, match.Index + match.Length))
            {
                continue;
            }

            alphaSpans.Add((match.Index, match.Index + match.Length));
            TryAdd(candidates, keywords, text, match.Value, match.Index, match.Index + match.Length,
                CandidateKind.AlphaNumeric);
        }

        foreach (Match match in PlainNumericRegex.Matches(text))
        {
            if (OverlapsAny(prefixedSpans, match.Index, match.Index + match.Length) ||
                OverlapsAny(splitSpans, match.Index, match.Index + match.Length) ||
                OverlapsAny(alphaSpans, match.Index, match.Index + match.Length))
            {
                continue;
            }

            TryAdd(candidates, keywords, text, match.Value, match.Index, match.Index + match.Length,
                CandidateKind.PlainNumeric);
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        Candidate? best = null;
        foreach (var candidate in candidates)
        {
            if (best is null || IsBetter(candidate, best.Value))
            {
                best = candidate;
            }
        }

        return best?.Code;
    }

    private static string Normalize(string input)
    {
        var builder = new StringBuilder(input.Length);
        foreach (var ch in input)
        {
            // Full-width digits and Latin letters become ASCII. Punctuation is
            // intentionally left alone: a Chinese comma in "482913，5分钟" must
            // not turn into ",5" and make the code look like a decimal.
            if (ch is >= '\uFF10' and <= '\uFF19')
            {
                builder.Append((char)(ch - '\uFF10' + '0'));
            }
            else if (ch is >= '\uFF21' and <= '\uFF3A')
            {
                builder.Append((char)(ch - '\uFF21' + 'A'));
            }
            else if (ch is >= '\uFF41' and <= '\uFF5A')
            {
                builder.Append((char)(ch - '\uFF41' + 'a'));
            }
            else if (ch is '\u3000' or '\u00A0' or '\u2007' or '\u202F')
            {
                builder.Append(' ');
            }
            else if (ch is '\u200B' or '\u200C' or '\u200D' or '\uFEFF')
            {
                // Zero-width characters, often inserted by carriers, are dropped.
            }
            else
            {
                builder.Append(ch);
            }
        }

        return builder.ToString();
    }

    private static List<KeywordSpan> FindKeywords(string text)
    {
        var spans = new List<KeywordSpan>();
        foreach (Match match in ChineseKeywordRegex.Matches(text))
        {
            spans.Add(new KeywordSpan(match.Index, match.Index + match.Length));
        }

        foreach (Match match in EnglishKeywordRegex.Matches(text))
        {
            var prefixStart = Math.Max(0, match.Index - 24);
            var prefix = text[prefixStart..match.Index];
            if (NonVerificationCodePhrase.IsMatch(prefix))
            {
                continue;
            }

            spans.Add(new KeywordSpan(match.Index, match.Index + match.Length));
        }

        spans.Sort((left, right) => left.Start.CompareTo(right.Start));
        return spans;
    }

    private static string DigitsOf(Match match)
    {
        var builder = new StringBuilder(8);
        for (var i = 1; i < match.Groups.Count; i++)
        {
            if (match.Groups[i].Success)
            {
                builder.Append(match.Groups[i].Value);
            }
        }

        return builder.ToString();
    }

    private static bool LooksLikeDate(string text, Match match, string digits)
    {
        var raw = match.Value;
        // 2026-12-30 / 2026 12 30 must not become the 8-digit code 20261230.
        if (Regex.IsMatch(raw, @"^(?:19|20)\d{2}[-–— ]\d{1,2}[-–— ]\d{1,2}$"))
        {
            return true;
        }

        // A date elsewhere in the message must not make a real code look like one;
        // this helper only filters the candidate itself.
        var windowStart = Math.Max(0, match.Index - 2);
        var windowEnd = Math.Min(text.Length, match.Index + match.Length + 2);
        var context = text[windowStart..windowEnd];
        if (DateLikeRegex.IsMatch(context))
        {
            return true;
        }

        // "2026 12" (year/month) is not a split code.
        var groups = match.Groups.Cast<Group>().Skip(1).Where(g => g.Success).Select(g => g.Value).ToArray();
        var nearby = text[Math.Max(0, match.Index - 6)..Math.Min(text.Length, match.Index + match.Length + 6)];
        if (groups.Length == 2 &&
            Regex.IsMatch(groups[0], @"^(?:19|20)\d{2}$") &&
            Regex.IsMatch(groups[1], @"^(?:[1-9]|1[0-2])$") &&
            (nearby.Contains('年') || nearby.Contains('月')))
        {
            return true;
        }

        return false;
    }

    private static bool OverlapsAny(List<(int Start, int End)> spans, int start, int end)
    {
        foreach (var span in spans)
        {
            if (start < span.End && end > span.Start)
            {
                return true;
            }
        }

        return false;
    }

    private static void TryAdd(
        List<Candidate> candidates,
        List<KeywordSpan> keywords,
        string text,
        string code,
        int start,
        int end,
        CandidateKind kind)
    {
        if (string.IsNullOrEmpty(code))
        {
            return;
        }

        var bestGap = int.MaxValue;
        var afterKeyword = false;
        foreach (var keyword in keywords)
        {
            int gap;
            bool isAfter;
            if (start >= keyword.End)
            {
                gap = start - keyword.End;
                isAfter = true;
            }
            else if (end <= keyword.Start)
            {
                gap = keyword.Start - end;
                isAfter = false;
            }
            else
            {
                // Candidate overlaps the keyword itself (very unlikely).
                continue;
            }

            if (gap < bestGap)
            {
                bestGap = gap;
                afterKeyword = isAfter;
            }
        }

        if (bestGap == int.MaxValue)
        {
            return;
        }

        // Bare mixed alphanumeric tokens are noisy, so they need to sit close to
        // a keyword. Numeric codes farther away can still be legitimate (e.g. a
        // long SMS with details before the code), but 64 characters is the limit.
        if (kind == CandidateKind.AlphaNumeric && bestGap > 44)
        {
            return;
        }

        if (bestGap > 64)
        {
            return;
        }

        var score = 100;
        score += afterKeyword ? 24 : 8;
        score += Math.Max(0, 30 - Math.Min(bestGap, 30));
        score += kind switch
        {
            CandidateKind.Prefixed => 10,
            CandidateKind.SplitNumeric => 10,
            CandidateKind.AlphaNumeric => 8,
            _ => 0,
        };

        switch (code.Length)
        {
            case 6:
            case 7:
            case 8:
                score += 14;
                break;
            case 5:
                score += 8;
                break;
            case 4:
                score += 3;
                break;
        }

        if (kind == CandidateKind.AlphaNumeric)
        {
            score += 4;
        }

        // Context penalties.
        var before = text[Math.Max(0, start - 6)..start];
        var after = text[end..Math.Min(text.Length, end + 6)];

        if (code.Length == 4 && Regex.IsMatch(code, @"^(?:19|20)\d{2}$"))
        {
            var dateContext = text[Math.Max(0, start - 2)..Math.Min(text.Length, end + 10)];
            if (after.StartsWith('年') ||
                Regex.IsMatch(dateContext, @"(?:19|20)\d{2}[-/.年]\d{1,2}[-/.月]\d{1,2}日?"))
            {
                // A date is not a verification code. Dropping the candidate is
                // safer than returning a four-digit year when no code exists.
                return;
            }

            score -= 12;
        }

        if (kind == CandidateKind.AlphaNumeric)
        {
            if (Regex.IsMatch(code, @"^(?i)\d+(?:min|mins|hr|hrs|sec|secs|am|pm|kb|mb|gb)$"))
            {
                return;
            }

            if (!code.Any(char.IsUpper))
            {
                score -= 10;
            }
        }

        if (Regex.IsMatch(before, @"[¥￥$€£]\s*$") ||
            Regex.IsMatch(after, @"^\s*(?:元|块|美元|美金|RMB|CNY|USD|%|％)"))
        {
            score -= 35;
        }

        if (Regex.IsMatch(before, @"(?:尾号|后四位|末四位|ending|last)\s*[为是:]?\s*$"))
        {
            score -= 22;
        }

        if (Regex.IsMatch(after, @"^\s*(?:元|块|美元|美金|RMB|CNY|USD)") ||
            Regex.IsMatch(before, @"(?:订单|单号|账号|卡号|QQ|微信|电话|手机|客服)\s*(?:号|号码|为|是|:|：)?\s*$"))
        {
            score -= 18;
        }

        if (Regex.IsMatch(after, @"^\s*(?:分钟|秒|小时|天|年|月|日|周|%|％)") && code.Length != 6)
        {
            score -= 10;
        }

        candidates.Add(new Candidate(code, start, end, kind, bestGap, afterKeyword, score));
    }

    private static bool IsBetter(Candidate candidate, Candidate current)
    {
        if (candidate.Score != current.Score)
        {
            return candidate.Score > current.Score;
        }

        if (candidate.KeywordGap != current.KeywordGap)
        {
            return candidate.KeywordGap < current.KeywordGap;
        }

        if (candidate.AfterKeyword != current.AfterKeyword)
        {
            return candidate.AfterKeyword;
        }

        return candidate.Start < current.Start;
    }
}
