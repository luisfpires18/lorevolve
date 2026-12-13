using System.Globalization;
using System.Net;
using LorEvolve.Api.Features.Email;
using LorEvolve.Api.Features.Localization;

namespace LorEvolve.Api.Features.Admin;

/// <summary>
/// The email that carries an Admin's sign-up link: one sentence of what LorEvolve is, one button, the link written out
/// for a client that hides buttons, and when it stops working. Plain HTML tables with inline styles, which every mail
/// client renders, and a plain-text copy beside it. No image, so nothing is blocked or tracked; the name is set in type.
/// English or European Portuguese (#109): only the words differ.
/// </summary>
public static class SignUpEmail
{
    public const string Subject = "Your invitation to LorEvolve";

    public const string SubjectPortuguese = "O teu convite para o LorEvolve";

    // The host runs with InvariantGlobalization, so a pt-PT CultureInfo would still print English month names.
    private static readonly string[] MonthsPortuguese =
    [
        "janeiro", "fevereiro", "março", "abril", "maio", "junho",
        "julho", "agosto", "setembro", "outubro", "novembro", "dezembro",
    ];

    public static AppEmailMessage For(string to, string link, DateTime expiresAt, string language = RequestLanguage.English)
    {
        var pt = language == RequestLanguage.Portuguese;

        // English: "13 November 2026". Portuguese: "13 de novembro de 2026".
        var until = pt
            ? $"{expiresAt.Day} de {MonthsPortuguese[expiresAt.Month - 1]} de {expiresAt.Year}"
            : expiresAt.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        var href = WebUtility.HtmlEncode(link);

        var subject = pt ? SubjectPortuguese : Subject;
        var heading = pt ? "Tens um convite para o LorEvolve" : "You&rsquo;re invited to LorEvolve";
        var headingText = pt ? "Tens um convite para o LorEvolve" : "You're invited to LorEvolve";
        var aboutA = pt
            ? "O LorEvolve é a casa dos teus universos: lore que moldas com os teus próprios tipos, árvores genealógicas,"
            : "LorEvolve is a home for your worlds: lore you shape with your own types, family trees, maps,";
        var aboutB = pt
            ? "mapas, cronologias dos acontecimentos e as histórias que contas neles."
            : "timelines and the stories you tell in them.";
        var create = pt ? "Cria a tua conta" : "Create your account";
        var createColon = pt ? "Cria a tua conta:" : "Create your account:";
        var orOpen = pt ? "Ou abre este link:" : "Or open this link:";
        var questions = pt ? "Dúvidas" : "Questions";
        var worksFor = pt
            ? $"O link funciona só para este endereço de email, até {until}."
            : $"The link works for this email address only, until {until}.";
        var ignore = pt
            ? "Se não estavas à espera disto, podes ignorar este email: nada acontece enquanto o link não for usado."
            : "If you weren't expecting this, you can ignore it: nothing happens unless the link is used.";
        var ignoreA = pt ? "Se não estavas à espera disto, podes ignorar este email:" : "If you weren&rsquo;t expecting";
        var ignoreB = pt ? "nada acontece enquanto o link não for usado." : "this, you can ignore it: nothing happens unless the link is used.";

        var text = $"""
            {headingText}

            {aboutA} {aboutB}

            {createColon}
            {link}

            {worksFor}

            {ignore}

            LorEvolve: https://lorevolve.com
            {questions}: support@lorevolve.com
            """;

        var html = EmailLayout.Html(
            pt, subject, heading, [aboutA, aboutB], href, create, orOpen, [$"{worksFor} {ignoreA}", ignoreB], questions);

        return new AppEmailMessage(to, subject, html, text);
    }
}
