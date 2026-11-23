namespace Granary.Api.Services.Auth;

public readonly record struct ActorContext(Guid UserId, bool IsAdmin)
{
    public bool IsAuthenticated => UserId != Guid.Empty;
}
