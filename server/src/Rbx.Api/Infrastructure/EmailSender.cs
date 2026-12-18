using System.Net;
using System.Net.Mail;

namespace Rbx.Api.Infrastructure;

public interface IEmailSender
{
    bool Configured { get; }
    Task SendAsync(string to, string subject, string textBody, CancellationToken ct = default);
}

// SMTP from config: Smtp:Host, Smtp:Port (587), Smtp:User, Smtp:Password, Smtp:From (support@ryzon.wtf),
// Smtp:FromName (Ryzon), Smtp:Ssl (true = STARTTLS/TLS). With no host nothing is sent and callers must say so.
public class SmtpEmailSender(IConfiguration cfg, ILogger<SmtpEmailSender> log) : IEmailSender
{
    public bool Configured => !string.IsNullOrWhiteSpace(cfg["Smtp:Host"]);

    public async Task SendAsync(string to, string subject, string textBody, CancellationToken ct = default)
    {
        if (!Configured) throw ApiException.BadRequest(30, "Email sending is not set up yet on Ryzon. Try again later.");
        using var client = new SmtpClient(cfg["Smtp:Host"], cfg.GetValue("Smtp:Port", 587))
        {
            EnableSsl = cfg.GetValue("Smtp:Ssl", true), DeliveryMethod = SmtpDeliveryMethod.Network, Timeout = 15000,
        };
        if (cfg["Smtp:User"] is { Length: > 0 } user) client.Credentials = new NetworkCredential(user, cfg["Smtp:Password"]);
        using var msg = new MailMessage(new MailAddress(cfg["Smtp:From"] is { Length: > 0 } f ? f : "support@ryzon.wtf", cfg["Smtp:FromName"] ?? "Ryzon"), new MailAddress(to))
        {
            Subject = subject, Body = textBody, IsBodyHtml = false,
        };
        try { await client.SendMailAsync(msg, ct); }
        catch (Exception e) when (e is SmtpException or InvalidOperationException)
        {
            log.LogWarning("email to {Domain} failed: {Error}", to[(to.IndexOf('@') + 1)..], e.Message);
            throw ApiException.BadRequest(31, "Ryzon could not send the email right now. Try again in a few minutes.");
        }
    }
}
