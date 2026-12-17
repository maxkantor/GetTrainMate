using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using GetTrainMate.Api.Models;

namespace GetTrainMate.Api.Services.PartnerOutreach;

public static class PartnerEmailMime
{
    public static byte[] BuildRaw(
        string fromName,
        string fromEmail,
        string to,
        string replyTo,
        string subject,
        string text,
        string html,
        string? inReplyTo = null,
        IReadOnlyList<string>? references = null,
        string? listUnsubscribeUrl = null,
        string? configurationSet = null,
        string? internalMessageId = null)
    {
        PartnerOutreachRules.AssertNoMojibake(subject, "subject");
        PartnerOutreachRules.AssertNoMojibake(text, "text");
        PartnerOutreachRules.AssertNoMojibake(html, "html");

        var boundary = "gtm" + Guid.NewGuid().ToString("N");
        var headers = new List<string>
        {
            $"From: {fromName} <{fromEmail}>",
            $"To: {to}",
            $"Reply-To: {replyTo}",
            $"Subject: {EncodeHeader(subject)}",
            "MIME-Version: 1.0",
            $"Content-Type: multipart/alternative; boundary=\"{boundary}\"",
            "X-GetTrainMate-Channel: partner-outreach"
        };
        if (!string.IsNullOrWhiteSpace(inReplyTo))
            headers.Add($"In-Reply-To: {inReplyTo.Trim()}");
        if (references is { Count: > 0 })
            headers.Add("References: " + string.Join(' ', references));
        if (!string.IsNullOrWhiteSpace(listUnsubscribeUrl))
        {
            headers.Add($"List-Unsubscribe: <{listUnsubscribeUrl}>");
            headers.Add("List-Unsubscribe-Post: List-Unsubscribe=One-Click");
        }
        if (!string.IsNullOrWhiteSpace(configurationSet))
            headers.Add($"X-SES-CONFIGURATION-SET: {configurationSet}");
        if (!string.IsNullOrWhiteSpace(internalMessageId))
        {
            headers.Add($"X-GetTrainMate-MessageId: {internalMessageId}");
            // SES also accepts message tags via MIME for config-set event correlation.
            headers.Add($"X-SES-MESSAGE-TAGS: gtm_mid={internalMessageId}");
        }

        var raw = string.Join("\r\n", headers) + "\r\n\r\n"
            + $"--{boundary}\r\n"
            + "Content-Type: text/plain; charset=UTF-8\r\n"
            + "Content-Transfer-Encoding: quoted-printable\r\n\r\n"
            + EncodeQuotedPrintable(text) + "\r\n"
            + $"--{boundary}\r\n"
            + "Content-Type: text/html; charset=UTF-8\r\n"
            + "Content-Transfer-Encoding: quoted-printable\r\n\r\n"
            + EncodeQuotedPrintable(html) + "\r\n"
            + $"--{boundary}--\r\n";
        return Encoding.UTF8.GetBytes(raw);
    }

    public static (string Subject, string Text, string Html) RenderDefault(
        string organizationName,
        string partnerUrl,
        string partnerCode,
        string unsubscribeUrl,
        string postalAddress,
        string? marketLabel = null,
        string? language = "en",
        string? organizationType = null,
        string? prospectKind = null,
        string? campaignId = null,
        string? notes = null)
    {
        if (!MarketCampaignCatalog.IsApprovedOutreachLanguage(language))
            throw new InvalidOperationException("No approved human-reviewed template for this language.");
        var org = organizationName.Trim();
        var market = string.IsNullOrWhiteSpace(marketLabel) ? "your area" : marketLabel.Trim();
        var lang = (language ?? "en").Trim().ToLowerInvariant();
        var url = AppendPartnerUtm(partnerUrl, campaignId, partnerCode);
        var kind = !string.IsNullOrWhiteSpace(prospectKind)
            ? prospectKind.Trim().ToUpperInvariant()
            : PartnerCrmLifecycle.NormalizeProspectKind(organizationType);
        // CRM notes (tier, pitch angle, cautions, source) must never enter outbound copy.
        // Pitch personalization belongs in human-edited drafts, not verbatim note injection.
        _ = notes;
        var pitchAngle = (string?)null;

        // Brand-led only — never personal founder identity or partnership pitch.
        _ = partnerCode;
        string subject;
        string text;
        if (lang == "es")
        {
            subject = $"Ayude a los miembros de {org} a encontrar compañeros de entrenamiento locales";
            var angleEs = string.IsNullOrWhiteSpace(pitchAngle) ? "" : $"{pitchAngle}\n\n";
            text = $"Hola, equipo de {org},\n\n"
                + "GetTrainMate ayuda a las personas a conectar a través de entrenamientos, deportes y actividades reales — desde el gimnasio y correr hasta pickleball, tenis y más.\n\n"
                + $"Estamos presentando GetTrainMate a comunidades fitness en {market}, y pensamos que podría ser útil para {org}.\n\n"
                + angleEs
                + "Pueden probar GetTrainMate ustedes mismos o compartir esta invitación con sus miembros:\n\n"
                + $"{url}\n\n"
                + "No tiene costo compartirlo y no se requiere integración.\n\n"
                + "GetTrainMate\nhttps://gettrainmate.com/\n\n"
                + "GetTrainMate no vende listas de miembros y la participación no garantiza un match.\n"
                + $"Cancelar suscripción: {unsubscribeUrl}\n"
                + postalAddress;
        }
        else if (lang == "ru")
        {
            subject = $"Помогите участникам {org} найти локальных партнёров для тренировок";
            var angleRu = string.IsNullOrWhiteSpace(pitchAngle) ? "" : $"{pitchAngle}\n\n";
            text = $"Здравствуйте, команда {org},\n\n"
                + "GetTrainMate помогает людям знакомиться через тренировки, спорт и реальные активности — от зала и бега до pickleball, тенниса и другого.\n\n"
                + $"Мы знакомим GetTrainMate с фитнес-сообществами в {market} и подумали, что это может быть полезно для {org}.\n\n"
                + angleRu
                + "Вы можете попробовать GetTrainMate сами или поделиться этим приглашением с участниками:\n\n"
                + $"{url}\n\n"
                + "Делиться приглашением бесплатно, интеграция не нужна.\n\n"
                + "GetTrainMate\nhttps://gettrainmate.com/\n\n"
                + "GetTrainMate не продаёт списки участников; участие не гарантирует match.\n"
                + $"Отписаться: {unsubscribeUrl}\n"
                + postalAddress;
        }
        else
        {
            (subject, text) = RenderEnglishByKind(org, url, partnerCode, unsubscribeUrl, postalAddress, market, kind, pitchAngle);
        }
        var html = DefaultHtml(org, url, partnerCode, unsubscribeUrl, postalAddress, subject, market, lang, kind, pitchAngle);
        if (Regex.IsMatch(text, "TRAIN-mode|not dating-first", RegexOptions.IgnoreCase))
            throw new InvalidOperationException("Forbidden pitch language");
        PartnerOutreachRules.AssertNoMojibake(text, "text");
        PartnerOutreachRules.AssertNoMojibake(html, "html");
        return (subject, text, html);
    }

    public static (string Subject, string Text, string Html) RenderForProspect(
        PartnerProspect p,
        string partnerUrl,
        string unsubscribeUrl,
        string postalAddress,
        string? marketLabel = null)
    {
        return RenderDefault(
            p.OrganizationName,
            partnerUrl,
            p.PartnerCode ?? "",
            unsubscribeUrl,
            postalAddress,
            marketLabel ?? p.Metro ?? p.City,
            p.CampaignLanguage,
            p.OrganizationType,
            p.ProspectKind,
            p.CampaignId,
            p.Notes);
    }

    /// <summary>
    /// CRM notes must never be injected into outbound email subject/body.
    /// Always returns null; kept for call-site compatibility and tests.
    /// </summary>
    public static string? SanitizePitchAngle(string? notes)
    {
        _ = notes;
        return null;
    }

    /// <summary>True when a paragraph looks like an internal CRM annotation (tier / pitch angle / ops instructions).</summary>
    public static bool LooksLikeInternalCrmNote(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return false;
        return Regex.IsMatch(
            line,
            @"\bTier\s*\d\b|Pitch\s*angle\s*:|TRAIN-led|TRAIN-mode|Ready\s+queue|Automatic\s+OFF|do not send|do not claim|\[Manual contact|not dating-first|partnership|founder",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    /// <summary>
    /// Removes a leaked internal CRM note paragraph from unsent draft text/html.
    /// Preserves surrounding brand copy and the partner landing link.
    /// </summary>
    public static (string Text, string Html, bool Changed) StripLeakedInternalNotes(string? bodyText, string? bodyHtml)
    {
        var text = bodyText ?? "";
        var html = bodyHtml ?? "";
        var nextText = StripLeakedInternalNoteFromText(text);
        var nextHtml = StripLeakedInternalNoteFromHtml(html);
        var changed = !string.Equals(text, nextText, StringComparison.Ordinal)
                      || !string.Equals(html, nextHtml, StringComparison.Ordinal);
        return (nextText, nextHtml, changed);
    }

    public static string StripLeakedInternalNoteFromText(string text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        text = ReplaceInternalNoteBridge(
            text,
            @"(thought it could be useful for .+?\.)(\r?\n\r?\n)(?!You can try GetTrainMate)(.+?)(\r?\n\r?\n)(You can try GetTrainMate)",
            keepGroup1: 1, keepGroupCta: 5);
        text = ReplaceInternalNoteBridge(
            text,
            @"(pensamos que podría ser útil para .+?\.)(\r?\n\r?\n)(?!Pueden probar GetTrainMate)(.+?)(\r?\n\r?\n)(Pueden probar GetTrainMate)",
            keepGroup1: 1, keepGroupCta: 5);
        text = ReplaceInternalNoteBridge(
            text,
            @"(подумали, что это может быть полезно для .+?\.)(\r?\n\r?\n)(?!Вы можете попробовать GetTrainMate)(.+?)(\r?\n\r?\n)(Вы можете попробовать GetTrainMate)",
            keepGroup1: 1, keepGroupCta: 5);
        return text;
    }

    public static string StripLeakedInternalNoteFromHtml(string html)
    {
        if (string.IsNullOrEmpty(html)) return html ?? "";
        html = ReplaceInternalNoteHtmlBridge(
            html,
            @"(thought it could be useful for .+?\.</p>)\s*<p>(.+?)</p>\s*(<p>You can try GetTrainMate)",
            noteGroup: 2);
        html = ReplaceInternalNoteHtmlBridge(
            html,
            @"(pensamos que podría ser útil para .+?\.</p>)\s*<p>(.+?)</p>\s*(<p>Pueden probar GetTrainMate)",
            noteGroup: 2);
        html = ReplaceInternalNoteHtmlBridge(
            html,
            @"(подумали, что это может быть полезно для .+?\.</p>)\s*<p>(.+?)</p>\s*(<p>Вы можете попробовать GetTrainMate)",
            noteGroup: 2);
        return html;
    }

    static string ReplaceInternalNoteBridge(string text, string pattern, int keepGroup1, int keepGroupCta)
    {
        return Regex.Replace(
            text,
            pattern,
            m =>
            {
                var note = m.Groups[3].Value;
                if (!LooksLikeInternalCrmNote(note)) return m.Value;
                return m.Groups[keepGroup1].Value + m.Groups[2].Value + m.Groups[keepGroupCta].Value;
            },
            RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    static string ReplaceInternalNoteHtmlBridge(string html, string pattern, int noteGroup)
    {
        return Regex.Replace(
            html,
            pattern,
            m =>
            {
                var note = WebUtility.HtmlDecode(m.Groups[noteGroup].Value);
                if (!LooksLikeInternalCrmNote(note)) return m.Value;
                return m.Groups[1].Value + m.Groups[3].Value;
            },
            RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    static (string Subject, string Text) RenderEnglishByKind(
        string org, string url, string partnerCode, string unsub, string postal, string market, string kind, string? pitchAngle = null)
    {
        // Brand-led template — kind kept for API compatibility; copy is unified.
        _ = partnerCode;
        _ = kind;
        var subject = $"Help {org} members find local training partners";
        var angle = string.IsNullOrWhiteSpace(pitchAngle) ? "" : $"{pitchAngle.Trim()}\n\n";
        var text = $"Hi {org} team,\n\n"
            + "GetTrainMate helps people connect through workouts, sports and real-world activities — from gym training and running to pickleball, tennis and more.\n\n"
            + $"We're introducing GetTrainMate to fitness communities in {market}, and thought it could be useful for {org}.\n\n"
            + angle
            + "You can try GetTrainMate yourself or share this invitation with your members:\n\n"
            + $"{url}\n\n"
            + "There is no cost to share it and no integration required.\n\n"
            + "GetTrainMate\nhttps://gettrainmate.com/\n\n"
            + "GetTrainMate does not sell member lists, and participation does not guarantee a match.\n"
            + $"Unsubscribe: {unsub}\n"
            + postal;
        return (subject, text);
    }

    /// <summary>Append standard partner UTM params when missing.</summary>
    public static string AppendPartnerUtm(string partnerUrl, string? campaignId, string? partnerCode)
    {
        if (string.IsNullOrWhiteSpace(partnerUrl)) return partnerUrl ?? "";
        if (!Uri.TryCreate(partnerUrl, UriKind.Absolute, out var uri)) return partnerUrl;
        var query = uri.Query.TrimStart('?');
        var hasUtm = query.Contains("utm_source=", StringComparison.OrdinalIgnoreCase);
        if (hasUtm) return partnerUrl;
        var sep = string.IsNullOrEmpty(query) ? "?" : "&";
        var campaign = string.IsNullOrWhiteSpace(campaignId) ? "partner" : campaignId.Trim();
        var code = string.IsNullOrWhiteSpace(partnerCode) ? "" : partnerCode.Trim();
        var utm = $"utm_source=partner_outreach&utm_medium=email&utm_campaign={Uri.EscapeDataString(campaign)}";
        if (!string.IsNullOrEmpty(code))
            utm += $"&ref={Uri.EscapeDataString(code)}";
        return partnerUrl + sep + utm;
    }

    public static string DefaultHtml(string org, string url, string code, string unsub, string postal, string title, string? marketLabel = null, string lang = "en", string? kind = null, string? pitchAngle = null)
    {
        string E(string s) => WebUtility.HtmlEncode(s);
        _ = code;
        _ = kind;
        var market = string.IsNullOrWhiteSpace(marketLabel) ? "your area" : marketLabel.Trim();
        var htmlLang = lang is "es" or "ru" ? lang : "en";
        var angleHtml = string.IsNullOrWhiteSpace(pitchAngle) ? "" : $"<p>{E(pitchAngle)}</p>";

        return "<!DOCTYPE html><html lang=\"" + htmlLang + "\"><head><meta charset=\"UTF-8\">"
            + "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">"
            + $"<title>{E(title)}</title></head>"
            + "<body style=\"margin:0;padding:0;background:#f3f4f6;\">"
            + "<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"background:#f3f4f6;\"><tr><td align=\"center\" style=\"padding:24px 12px;\">"
            + "<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"max-width:600px;background:#fff;border:1px solid #e5e7eb;border-radius:12px;overflow:hidden;\">"
            + "<tr><td style=\"padding:20px 24px;background:#0f172a;color:#fff;font-family:Arial,Helvetica,sans-serif;\">"
            + "<div style=\"font-size:20px;font-weight:700;\">GetTrainMate</div>"
            + $"<div style=\"font-size:13px;opacity:0.85;margin-top:4px;\">{E(market)}</div></td></tr>"
            + "<tr><td style=\"padding:28px 24px;font-family:Arial,Helvetica,sans-serif;color:#111827;font-size:16px;line-height:1.6;\">"
            + $"<p>Hi {E(org)} team,</p>"
            + "<p>GetTrainMate helps people connect through workouts, sports and real-world activities — from gym training and running to pickleball, tennis and more.</p>"
            + $"<p>We're introducing GetTrainMate to fitness communities in {E(market)}, and thought it could be useful for {E(org)}.</p>"
            + angleHtml
            + "<p>You can try GetTrainMate yourself or share this invitation with your members:</p>"
            + $"<p style=\"text-align:center;\"><a href=\"{E(url)}\" style=\"display:inline-block;background:#0f172a;color:#fff;text-decoration:none;padding:12px 22px;border-radius:8px;font-weight:700;\">Explore GetTrainMate</a></p>"
            + $"<p style=\"font-size:13px;color:#6b7280;word-break:break-all;\">{E(url)}</p>"
            + "<p>There is no cost to share it and no integration required.</p>"
            + "<p><strong>GetTrainMate</strong><br>"
            + "<a href=\"https://gettrainmate.com/\" style=\"color:#0f172a;\">https://gettrainmate.com/</a></p>"
            + "<p style=\"font-size:12px;color:#6b7280;border-top:1px solid #e5e7eb;padding-top:16px;\">GetTrainMate does not sell member lists, and participation does not guarantee a match.<br>"
            + $"<a href=\"{E(unsub)}\">Unsubscribe</a><br>{E(postal)}</p>"
            + "</td></tr></table></td></tr></table></body></html>";
    }

    public static string EncodeQuotedPrintable(string utf8Text)
    {
        var lines = utf8Text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        return string.Join("\r\n", lines.Select(EncodeQpLine));
    }

    public static string DecodeQuotedPrintable(string input)
    {
        var s = Regex.Replace(input, "=\r?\n", "");
        var bytes = new List<byte>();
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '=' && i + 2 < s.Length && Uri.IsHexDigit(s[i + 1]) && Uri.IsHexDigit(s[i + 2]))
            {
                bytes.Add(Convert.ToByte(s.Substring(i + 1, 2), 16));
                i += 2;
            }
            else bytes.Add((byte)s[i]);
        }
        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    public static string SanitizeHtml(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        var s = html;
        s = Regex.Replace(s, "<script[\\s\\S]*?</script>", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, "<iframe[\\s\\S]*?</iframe>", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, "<object[\\s\\S]*?</object>", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<img\b[^>]*>", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"on\w+\s*=\s*""[^""]*""", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"javascript:", "", RegexOptions.IgnoreCase);
        return s;
    }

    public static bool IsDangerousAttachment(string fileName, string contentType)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        var bad = new[] { ".exe", ".js", ".vbs", ".bat", ".cmd", ".scr", ".ps1", ".msi", ".dll", ".html", ".htm" };
        if (bad.Contains(ext)) return true;
        if (contentType.Contains("javascript", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    static string EncodeQpLine(string line)
    {
        var buf = Encoding.UTF8.GetBytes(line);
        var sb = new StringBuilder();
        var col = 0;
        void Emit(string token)
        {
            if (col + token.Length > 75)
            {
                sb.Append("=\r\n");
                col = 0;
            }
            sb.Append(token);
            col += token.Length;
        }
        for (var i = 0; i < buf.Length; i++)
        {
            var b = buf[i];
            var safe = (b >= 33 && b <= 60) || (b >= 62 && b <= 126);
            if (safe) Emit(((char)b).ToString());
            else if (b is 9 or 32)
            {
                if (i == buf.Length - 1) Emit("=" + b.ToString("X2"));
                else Emit(((char)b).ToString());
            }
            else Emit("=" + b.ToString("X2"));
        }
        return sb.ToString();
    }

    static string EncodeHeader(string value)
    {
        var s = value.Replace("\r", " ").Replace("\n", " ");
        if (s.All(c => c >= 32 && c <= 126)) return s;
        return "=?UTF-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(s)) + "?=";
    }
}

public static class UnsubscribeToken
{
    public static string Create(string recipientId, string secret, DateTimeOffset expiresAt)
    {
        var payload = recipientId + "|" + expiresAt.ToUnixTimeSeconds();
        var sig = Sign(payload, secret);
        return Base64Url(Encoding.UTF8.GetBytes(payload)) + "." + sig;
    }

    public static bool TryValidate(string token, string secret, out string recipientId, out DateTimeOffset expiresAt)
    {
        recipientId = "";
        expiresAt = default;
        var parts = token.Split('.', 2);
        if (parts.Length != 2) return false;
        string payload;
        try { payload = Encoding.UTF8.GetString(Base64UrlDecode(parts[0])); }
        catch { return false; }
        if (!string.Equals(Sign(payload, secret), parts[1], StringComparison.Ordinal)) return false;
        var bits = payload.Split('|');
        if (bits.Length != 2) return false;
        recipientId = bits[0];
        if (!long.TryParse(bits[1], out var unix)) return false;
        expiresAt = DateTimeOffset.FromUnixTimeSeconds(unix);
        return expiresAt > DateTimeOffset.UtcNow;
    }

    static string Sign(string payload, string secret)
    {
        using var h = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return Convert.ToHexString(h.ComputeHash(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
    }

    static string Base64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    static byte[] Base64UrlDecode(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        switch (s.Length % 4) { case 2: s += "=="; break; case 3: s += "="; break; }
        return Convert.FromBase64String(s);
    }
}

public static class InboundMimeParser
{
    public static ParsedInboundMessage Parse(string raw)
    {
        raw = raw.Replace("\r\n", "\n");
        var split = raw.Split("\n\n", 2);
        var headerBlock = split[0];
        var body = split.Length > 1 ? split[1] : "";
        var headers = ParseHeaderBlock(headerBlock);
        headers.TryGetValue("From", out var from);
        headers.TryGetValue("To", out var to);
        headers.TryGetValue("Subject", out var subject);
        headers.TryGetValue("Message-ID", out var messageId);
        headers.TryGetValue("In-Reply-To", out var inReplyTo);
        headers.TryGetValue("References", out var references);
        headers.TryGetValue("Date", out var date);
        headers.TryGetValue("Content-Type", out var contentType);
        headers.TryGetValue("Content-Transfer-Encoding", out var transferEncoding);
        headers.TryGetValue("Auto-Submitted", out var autoSubmitted);

        var (text, html) = ExtractBodies(body, contentType ?? "", transferEncoding);
        return new ParsedInboundMessage
        {
            From = from ?? "",
            To = to ?? "",
            Subject = subject ?? "",
            MessageId = messageId ?? "",
            InReplyTo = inReplyTo,
            References = string.IsNullOrWhiteSpace(references) ? Array.Empty<string>() : references.Split(' ', StringSplitOptions.RemoveEmptyEntries),
            DateHeader = date,
            ContentType = contentType ?? "",
            AutoSubmitted = autoSubmitted,
            TextBody = PartnerEmailMime.SanitizeHtml(text),
            HtmlBody = PartnerEmailMime.SanitizeHtml(html)
        };
    }

    /// <summary>
    /// DMARC rua=/ruf= and other automated reports land on partners@ and must not
    /// be treated as partner CRM replies.
    /// </summary>
    public static string? ClassifyIgnoreReason(ParsedInboundMessage parsed, string? rawMime = null)
    {
        var subject = parsed.Subject ?? "";
        var from = parsed.From ?? "";
        var text = parsed.TextBody ?? "";
        var contentType = parsed.ContentType ?? "";
        var hay = $"{subject}\n{from}\n{text}\n{contentType}\n{rawMime}";

        if (Regex.IsMatch(subject, @"Report\s+Domain\s*:", RegexOptions.IgnoreCase))
            return "dmarc_report";
        if (Regex.IsMatch(hay, @"aggregate\s+DMARC\s+report", RegexOptions.IgnoreCase))
            return "dmarc_report";
        if (Regex.IsMatch(contentType, @"multipart/report", RegexOptions.IgnoreCase)
            && Regex.IsMatch(contentType, @"report-type\s*=\s*feedback-report", RegexOptions.IgnoreCase))
            return "feedback_report";
        if (Regex.IsMatch(from, @"dmarc", RegexOptions.IgnoreCase)
            || Regex.IsMatch(from, @"noreply-dmarc", RegexOptions.IgnoreCase))
            return "dmarc_report";
        if (Regex.IsMatch(subject, @"\bDMARC\b", RegexOptions.IgnoreCase)
            && Regex.IsMatch(hay, @"Report(\s|-)?ID|rua=|ruf=", RegexOptions.IgnoreCase))
            return "dmarc_report";
        if (!string.IsNullOrWhiteSpace(parsed.AutoSubmitted)
            && !parsed.AutoSubmitted.Equals("no", StringComparison.OrdinalIgnoreCase)
            && Regex.IsMatch(hay, @"DMARC|feedback-report|mailer-daemon|postmaster", RegexOptions.IgnoreCase))
            return "automated_report";
        return null;
    }

    static Dictionary<string, string> ParseHeaderBlock(string headerBlock)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? last = null;
        foreach (var line in headerBlock.Split('\n'))
        {
            if (line.StartsWith(' ') || line.StartsWith('\t'))
            {
                if (last != null) headers[last] += " " + line.Trim();
                continue;
            }
            var i = line.IndexOf(':');
            if (i <= 0) continue;
            last = line[..i];
            headers[last] = line[(i + 1)..].Trim();
        }
        return headers;
    }

    static (string Text, string? Html) ExtractBodies(string body, string contentType, string? transferEncoding)
    {
        if (string.IsNullOrEmpty(body)) return ("", null);

        var boundary = ExtractBoundary(contentType);
        if (!string.IsNullOrEmpty(boundary) && contentType.Contains("multipart/", StringComparison.OrdinalIgnoreCase))
        {
            string? plain = null;
            string? html = null;
            foreach (var part in SplitMultipart(body, boundary))
            {
                var partSplit = part.Split("\n\n", 2);
                var partHeaders = ParseHeaderBlock(partSplit[0]);
                var partBody = partSplit.Length > 1 ? partSplit[1] : "";
                partHeaders.TryGetValue("Content-Type", out var partType);
                partHeaders.TryGetValue("Content-Transfer-Encoding", out var partEncoding);
                partHeaders.TryGetValue("Content-Disposition", out var disposition);
                if (!string.IsNullOrWhiteSpace(disposition)
                    && disposition.Contains("attachment", StringComparison.OrdinalIgnoreCase))
                    continue;
                var decoded = DecodePartBody(partBody.TrimEnd('-', '\n', '\r'), partEncoding);
                if (string.IsNullOrWhiteSpace(partType)) continue;
                if (partType.Contains("text/plain", StringComparison.OrdinalIgnoreCase) && plain == null)
                    plain = decoded;
                else if (partType.Contains("text/html", StringComparison.OrdinalIgnoreCase) && html == null)
                    html = decoded;
            }
            if (plain != null || html != null)
                return (plain ?? StripTags(html ?? ""), html);
        }

        var single = DecodePartBody(body, transferEncoding);
        if (contentType.Contains("text/html", StringComparison.OrdinalIgnoreCase)
            || single.Contains("<html", StringComparison.OrdinalIgnoreCase))
            return (StripTags(single), single);
        return (single, single.Contains("<html", StringComparison.OrdinalIgnoreCase) ? single : null);
    }

    static string? ExtractBoundary(string contentType)
    {
        var m = Regex.Match(contentType ?? "", @"boundary\s*=\s*""?([^"";]+)""?", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.Trim() : null;
    }

    static IEnumerable<string> SplitMultipart(string body, string boundary)
    {
        var token = "--" + boundary;
        var parts = body.Split(new[] { token }, StringSplitOptions.None);
        foreach (var part in parts)
        {
            var p = part.Trim('\n', '\r', ' ');
            if (string.IsNullOrWhiteSpace(p) || p == "--" || p.StartsWith("--"))
                continue;
            yield return p;
        }
    }

    static string DecodePartBody(string body, string? transferEncoding)
    {
        if (string.IsNullOrEmpty(body)) return "";
        var enc = transferEncoding ?? "";
        if (enc.Contains("quoted-printable", StringComparison.OrdinalIgnoreCase)
            || body.Contains("=3D") || Regex.IsMatch(body, @"=[0-9A-Fa-f]{2}"))
            return PartnerEmailMime.DecodeQuotedPrintable(body);
        if (enc.Contains("base64", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var cleaned = Regex.Replace(body, @"\s+", "");
                return Encoding.UTF8.GetString(Convert.FromBase64String(cleaned));
            }
            catch
            {
                return body;
            }
        }
        return body;
    }

    static string StripTags(string html) =>
        Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " ")), @"\s+", " ").Trim();
}

public sealed class ParsedInboundMessage
{
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public string Subject { get; set; } = "";
    public string MessageId { get; set; } = "";
    public string? InReplyTo { get; set; }
    public string[] References { get; set; } = Array.Empty<string>();
    public string? DateHeader { get; set; }
    public string ContentType { get; set; } = "";
    public string? AutoSubmitted { get; set; }
    public string TextBody { get; set; } = "";
    public string? HtmlBody { get; set; }
}

public static class SesTagRules
{
    public static IReadOnlyDictionary<string, string> CampaignTags(string internalMessageId) =>
        new Dictionary<string, string> { ["gtm_mid"] = internalMessageId };

    public static void AssertNoPii(IReadOnlyDictionary<string, string> tags)
    {
        foreach (var kv in tags)
        {
            if (kv.Value.Contains('@') || kv.Key.Contains("email", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("PII is not allowed in SES tags");
        }
    }
}
