using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using MimeKit;
using MedicalManager.Data;

namespace MedicalManager.Components.Account;

internal sealed class SmtpEmailSender : IAppEmailSender
{
    private readonly EmailOptions _options;
    private readonly ILogger<SmtpEmailSender> _logger;
    private readonly IHostEnvironment _environment;

    public SmtpEmailSender(
        IOptions<EmailOptions> options,
        ILogger<SmtpEmailSender> logger,
        IHostEnvironment environment)
    {
        _options = options.Value;
        _logger = logger;
        _environment = environment;
    }

    public Task SendWelcomeEmailAsync(ApplicationUser user, string email, bool forDoctor = false, CancellationToken cancellationToken = default)
    {
        var (html, plainText) = EmailTemplates.Welcome(user.DisplayName, forDoctor);
        var subject = forDoctor ? "Welcome to Medical Manager, doctor" : "Welcome to Medical Manager";
        return SendAsync(email, subject, html, plainText, cancellationToken);
    }

    public async Task<bool> SendMonitorShareAsync(
        string email,
        string patientName,
        string link,
        string code,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.Smtp.Password))
        {
            _logger.LogWarning("Email SMTP password is not configured. The family monitor share was not emailed.");
            return false;
        }

        var (html, plainText) = EmailTemplates.MonitorShare(patientName, link, code);
        await SendAsync(email, "Medical Manager family monitor", html, plainText, cancellationToken);
        return true;
    }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_options.Smtp.Password)
        && (!string.IsNullOrWhiteSpace(_options.FromAddress) || !string.IsNullOrWhiteSpace(_options.Smtp.User));

    public async Task<bool> TrySendPrescriptionAsync(
        string email,
        string html,
        string plainText,
        CancellationToken cancellationToken = default,
        string? subject = null)
    {
        if (!IsConfigured)
        {
            _logger.LogWarning("Email is not configured. A prescription email was not sent.");
            return false;
        }

        var title = string.IsNullOrWhiteSpace(subject) ? "Medical Manager prescription" : subject.Trim();
        if (title.Length > 120)
            title = title[..120];

        try
        {
            await SendAsync(email, title, html, plainText, cancellationToken, quietFailure: true);
            return true;
        }
        catch (Exception)
        {
            _logger.LogError("A prescription email could not be sent.");
            throw new InvalidOperationException("The prescription email could not be sent.");
        }
    }

    public async Task<bool> TrySendMedicalTranscriptAsync(
        string email,
        string html,
        string plainText,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
        {
            _logger.LogWarning("Email is not configured. A medical transcript was not emailed.");
            return false;
        }

        try
        {
            await SendAsync(email, "Your medical visit transcript", html, plainText, cancellationToken, quietFailure: true);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "A medical transcript email was not sent.");
            return false;
        }
    }

    public async Task<bool> TrySendAccessApprovalAsync(
        string email,
        string doctorName,
        string records,
        string code,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
        {
            _logger.LogWarning("Email is not configured. An access approval email was not sent.");
            return false;
        }

        try
        {
            var (html, plainText) = EmailTemplates.AccessApproval(doctorName, records, code);
            await SendAsync(email, "Medical Manager approval request", html, plainText, cancellationToken, quietFailure: true);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "An access approval email was not sent.");
            return false;
        }
    }

    public Task SendConfirmationLinkAsync(ApplicationUser user, string email, string confirmationLink)
    {
        var (html, plainText) = EmailTemplates.EmailConfirmation(confirmationLink);
        return SendAsync(email, "Confirm your Medical Manager email", html, plainText, CancellationToken.None);
    }

    public Task SendPasswordResetLinkAsync(ApplicationUser user, string email, string resetLink)
    {
        var (html, plainText) = EmailTemplates.PasswordReset(resetLink);
        return SendAsync(email, "Reset your Medical Manager password", html, plainText, CancellationToken.None);
    }

    public Task SendPasswordResetCodeAsync(ApplicationUser user, string email, string resetCode)
    {
        var plainText = $"Your Medical Manager password reset code is: {resetCode}";
        var html = $"""
            <p>Your Medical Manager password reset code is:</p>
            <p style="font-size:24px;font-weight:600;letter-spacing:4px;">{System.Net.WebUtility.HtmlEncode(resetCode)}</p>
            """;
        return SendAsync(email, "Reset your Medical Manager password", html, plainText, CancellationToken.None);
    }

    private async Task SendAsync(
        string to,
        string subject,
        string htmlBody,
        string plainTextBody,
        CancellationToken cancellationToken,
        bool quietFailure = false)
    {
        if (string.IsNullOrWhiteSpace(to))
        {
            _logger.LogWarning("Skipped sending email with subject '{Subject}' because the recipient address was empty.", subject);
            return;
        }

        var smtpPassword = _options.Smtp.Password;
        if (string.IsNullOrWhiteSpace(smtpPassword))
        {
            _logger.LogWarning(
                "Email SMTP password is not configured. An email with subject '{Subject}' was not sent.",
                subject);

            if (_environment.IsDevelopment())
            {
                _logger.LogInformation(
                    "DEV EMAIL FALLBACK — Subject: {Subject}. The message body was not written to the log.",
                    subject);
            }

            return;
        }

        var fromAddress = string.IsNullOrWhiteSpace(_options.FromAddress)
            ? _options.Smtp.User
            : _options.FromAddress;
        if (string.IsNullOrWhiteSpace(fromAddress))
        {
            _logger.LogError("Email FromAddress and Smtp.User are not configured. The message was not sent.");
            return;
        }

        var smtpUser = string.IsNullOrWhiteSpace(_options.Smtp.User)
            ? fromAddress
            : _options.Smtp.User;

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(_options.FromDisplayName, fromAddress));
        message.To.Add(MailboxAddress.Parse(to));
        message.Subject = subject;
        message.Body = new BodyBuilder
        {
            HtmlBody = htmlBody,
            TextBody = plainTextBody
        }.ToMessageBody();

        try
        {
            using var client = new SmtpClient();
            await client.ConnectAsync(_options.Smtp.Host, _options.Smtp.Port, SecureSocketOptions.StartTls, cancellationToken);
            await client.AuthenticateAsync(smtpUser, smtpPassword, cancellationToken);
            await client.SendAsync(message, cancellationToken);
            await client.DisconnectAsync(true, cancellationToken);

            _logger.LogInformation("Sent an email with subject '{Subject}'.", subject);
        }
        catch (Exception ex)
        {
            if (quietFailure)
                _logger.LogError("Failed to send an email with subject '{Subject}'.", subject);
            else
                _logger.LogError(ex, "Failed to send an email with subject '{Subject}'.", subject);
            throw;
        }
    }
}
