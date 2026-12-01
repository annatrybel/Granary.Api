namespace Granary.Api.Services.Localization;

public interface IRequestLanguageAccessor
{
    ResolvedLanguage Current { get; }

    string CurrentCode => Current.Code;

    Guid CurrentId => Current.Id;
}

public sealed class RequestLanguageAccessor : IRequestLanguageAccessor
{
    private ResolvedLanguage _current = new(Guid.Empty, "pl", true, "Polski");

    public ResolvedLanguage Current => _current;

    internal void SetCurrent(ResolvedLanguage language) => _current = language;
}
