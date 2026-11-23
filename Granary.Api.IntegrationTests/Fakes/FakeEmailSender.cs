using System.Collections.Concurrent;
using Microsoft.AspNetCore.Identity.UI.Services;

namespace Granary.Api.IntegrationTests.Fakes;

public sealed record CapturedEmail(string To, string Subject, string HtmlBody);

public sealed class FakeEmailSender : IEmailSender
{
    private readonly Lock _sync = new();
    private readonly ConcurrentQueue<CapturedEmail> _emails = new();
    private Func<string, string, string, Exception?>? _failureFactory;

    public IReadOnlyList<CapturedEmail> SentEmails => _emails.ToArray();

    public void Clear()
    {
        while (_emails.TryDequeue(out _))
        {
        }
    }

    public void SetFailure(Func<string, string, string, Exception?>? failureFactory)
    {
        lock (_sync)
        {
            _failureFactory = failureFactory;
        }
    }

    public Task SendEmailAsync(string email, string subject, string htmlMessage)
    {
        Func<string, string, string, Exception?>? failureFactory;
        lock (_sync)
        {
            failureFactory = _failureFactory;
        }

        var ex = failureFactory?.Invoke(email, subject, htmlMessage);
        if (ex is not null)
        {
            return Task.FromException(ex);
        }

        _emails.Enqueue(new CapturedEmail(email, subject, htmlMessage));
        return Task.CompletedTask;
    }
}
