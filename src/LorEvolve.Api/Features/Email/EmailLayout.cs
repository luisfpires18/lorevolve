namespace LorEvolve.Api.Features.Email;

/// <summary>
/// The shared HTML shell of the app's link emails (sign-up, password reset): plain tables with inline styles that every
/// mail client renders, the name set in type, one call-to-action button, the link written out, a note and the footer.
/// Each email keeps its own words and subject and passes them in; the shell never encodes them, so a caller passes text
/// already safe for HTML (and a link already passed through <c>WebUtility.HtmlEncode</c>).
/// </summary>
public static class EmailLayout
{
    // Each line of a multi-line paragraph sits on its own line in the HTML, at the paragraph's indent.
    private const string LineBreak = "\n              ";

    /// <summary>The HTML body. <paramref name="intro"/> and <paramref name="note"/> are paragraph lines; <paramref name="href"/> is HTML-encoded.</summary>
    public static string Html(
        bool pt,
        string subject,
        string heading,
        IEnumerable<string> intro,
        string href,
        string callToAction,
        string orOpen,
        IEnumerable<string> note,
        string questions)
    {
        var introHtml = string.Join(LineBreak, intro);
        var noteHtml = string.Join(LineBreak, note);

        return $$"""
            <!doctype html>
            <html lang="{{(pt ? "pt-PT" : "en")}}">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <meta name="color-scheme" content="light dark">
            <meta name="supported-color-schemes" content="light dark">
            <title>{{subject}}</title>
            </head>
            <body style="margin:0;padding:0;background:#f4f1ea;">
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="background:#f4f1ea;">
              <tr>
                <td align="center" style="padding:32px 16px;">
                  <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="max-width:560px;">
                    <tr>
                      <td style="padding:0 8px 20px;font-family:Georgia,'Times New Roman',serif;font-size:26px;letter-spacing:0.02em;color:#191713;">
                        LorEvolve
                      </td>
                    </tr>
                    <tr>
                      <td style="background:#ffffff;border:1px solid #e3ddd0;border-radius:12px;padding:32px 28px;font-family:-apple-system,'Segoe UI',Roboto,Helvetica,Arial,sans-serif;color:#191713;">
                        <h1 style="margin:0 0 16px;font-family:Georgia,'Times New Roman',serif;font-size:24px;font-weight:normal;line-height:1.3;color:#191713;">
                          {{heading}}
                        </h1>
                        <p style="margin:0 0 24px;font-size:16px;line-height:1.6;color:#3d382f;">
                          {{introHtml}}
                        </p>
                        <table role="presentation" cellpadding="0" cellspacing="0" border="0" style="margin:0 0 24px;">
                          <tr>
                            <td style="border-radius:8px;background:#191713;">
                              <a href="{{href}}" style="display:inline-block;padding:14px 26px;font-size:16px;font-weight:600;color:#f4f1ea;text-decoration:none;border-radius:8px;">
                                {{callToAction}}
                              </a>
                            </td>
                          </tr>
                        </table>
                        <p style="margin:0 0 8px;font-size:14px;line-height:1.6;color:#675f53;">
                          {{orOpen}}
                        </p>
                        <p style="margin:0 0 24px;font-size:13px;line-height:1.5;word-break:break-all;">
                          <a href="{{href}}" style="color:#4f6bd6;">{{href}}</a>
                        </p>
                        <p style="margin:0;font-size:14px;line-height:1.6;color:#675f53;">
                          {{noteHtml}}
                        </p>
                      </td>
                    </tr>
                    <tr>
                      <td style="padding:20px 8px 0;font-family:-apple-system,'Segoe UI',Roboto,Helvetica,Arial,sans-serif;font-size:13px;line-height:1.6;color:#675f53;">
                        <a href="https://lorevolve.com" style="color:#675f53;">lorevolve.com</a>
                        &middot; {{questions}}: <a href="mailto:support@lorevolve.com" style="color:#675f53;">support@lorevolve.com</a>
                      </td>
                    </tr>
                  </table>
                </td>
              </tr>
            </table>
            </body>
            </html>
            """;
    }
}
