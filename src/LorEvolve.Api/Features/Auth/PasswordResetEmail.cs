using System.Net;
using LorEvolve.Api.Features.Email;
using LorEvolve.Api.Features.Localization;

namespace LorEvolve.Api.Features.Auth;

/// <summary>
/// The email that carries a password reset link (#69), in the same plain table layout as the sign-up email
/// (<see cref="Admin.SignUpEmail"/>): one button, the link written out, how long it works, and what to do if it was not asked
/// for. A plain-text copy beside it; no image. English or European Portuguese (#109): only the words differ.
/// </summary>
public static class PasswordResetEmail
{
    public const string Subject = "Reset your LorEvolve password";

    public const string SubjectPortuguese = "Repõe a tua palavra-passe do LorEvolve";

    public static AppEmailMessage For(string to, string link, string language = RequestLanguage.English)
    {
        var href = WebUtility.HtmlEncode(link);
        var pt = language == RequestLanguage.Portuguese;

        var subject = pt ? SubjectPortuguese : Subject;
        var heading = pt ? "Repõe a tua palavra-passe" : "Reset your password";
        var ask = pt
            ? "Alguém pediu para repor a palavra-passe da conta LorEvolve associada a este email."
            : "Someone asked to reset the password of the LorEvolve account for this email address.";
        var choose = pt ? "Escolhe uma nova palavra-passe" : "Choose a new password";
        var orOpen = pt ? "Ou abre este link:" : "Or open this link:";
        var questions = pt ? "Dúvidas" : "Questions";

        // The note's two halves sit on two lines in the HTML, as the English always did.
        var noteA = pt
            ? "O link funciona uma vez, durante 1 hora. Se não pediste isto, podes ignorar este email: a tua"
            : "The link works once, for 1 hour. If you didn&rsquo;t ask for this, you can ignore it: your";
        var noteB = pt ? "palavra-passe mantém-se." : "password stays as it is.";
        var noteText = pt
            ? "O link funciona uma vez, durante 1 hora. Se não pediste isto, podes ignorar este email: a tua palavra-passe mantém-se."
            : "The link works once, for 1 hour. If you didn't ask for this, you can ignore it: your password stays as it is.";

        var text = $"""
            {subject}

            {ask} {(pt ? "Escolhe uma nova aqui:" : "Choose a new one here:")}
            {link}

            {noteText}

            LorEvolve: https://lorevolve.com
            {questions}: support@lorevolve.com
            """;

        var html = EmailLayout.Html(
            pt, subject, heading, [ask], href, choose, orOpen, [noteA, noteB], questions);

        return new AppEmailMessage(to, subject, html, text);
    }
}
