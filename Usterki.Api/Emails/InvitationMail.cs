using System.Net.Mail;
using System.Text.Encodings.Web;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Usterki.Api.Emails;

public sealed record InvitationMail(Guid Id, string Recipient, string Token, DateTime ExpiresAtUtc);

public interface IInvitationMailSender
{
    Task SendAsync(InvitationMail mail, CancellationToken cancellationToken);
}

public sealed class SmtpInvitationMailSender(IOptions<InvitationEmailOptions> options) : IInvitationMailSender
{
    public async Task SendAsync(InvitationMail mail, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        using var message = InvitationMessageFactory.Create(settings, mail);
        using var smtp = new MailKit.Net.Smtp.SmtpClient
        {
            Timeout = 30000
        };
        var security = Enum.Parse<SecureSocketOptions>(settings.Security);
        await smtp.ConnectAsync(settings.Host, settings.Port, security, cancellationToken);
        if (!string.IsNullOrWhiteSpace(settings.UserName))
            await smtp.AuthenticateAsync(settings.UserName, settings.Password, cancellationToken);
        await smtp.SendAsync(new SendRequest(message), cancellationToken);
        await smtp.DisconnectAsync(true, cancellationToken);
    }
}

public static class InvitationMessageFactory
{
    public static MimeMessage Create(InvitationEmailOptions settings, InvitationMail mail)
    {
        var url = settings.LandingPageUrl + "#token=" + Uri.EscapeDataString(mail.Token);
        var safeUrl = HtmlEncoder.Default.Encode(url);
        var safeToken = HtmlEncoder.Default.Encode(mail.Token);
        var expires = mail.ExpiresAtUtc.ToString("yyyy-MM-dd HH:mm 'UTC'");
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress("Usterki", settings.FromAddress));
        message.To.Add(MailboxAddress.Parse(mail.Recipient));
        message.Subject = "Zaproszenie do lokalu — Usterki";
        message.MessageId = $"invitation-{mail.Id:N}@{new System.Net.Mail.MailAddress(settings.FromAddress).Host}";
        message.Body = new BodyBuilder
        {
            TextBody = $"Otrzymujesz zaproszenie mieszkańca do lokalu.\n" +
                $"Otwórz: {url}\n\nZaloguj się na konto z tym adresem e-mail i potwierdź przyjęcie.\n" +
                $"Kod do ręcznego wklejenia: {mail.Token}\nWażne do: {expires}.\n" +
                "Jeśli nie oczekujesz zaproszenia, zignoruj tę wiadomość.",
            HtmlBody = $"<h1>Zaproszenie do lokalu</h1><p>Otrzymujesz zaproszenie do aplikacji Usterki.</p>" +
                $"<p><a href=\"{safeUrl}\">Otwórz zaproszenie</a></p>" +
                "<p>Zaloguj się na konto z adresem e-mail, na który wysłano tę wiadomość, i potwierdź przyjęcie.</p>" +
                $"<p>Kod do ręcznego wklejenia:</p><pre>{safeToken}</pre><p>Ważne do: {expires}.</p>" +
                "<p>Jeśli nie oczekujesz zaproszenia, zignoruj tę wiadomość.</p>"
        }.ToMessageBody();
        return message;
    }
}
