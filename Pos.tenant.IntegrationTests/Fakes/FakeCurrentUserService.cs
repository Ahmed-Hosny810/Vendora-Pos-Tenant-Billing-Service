using Pos.tenant.Application.Interfaces.Services;

namespace Pos.tenant.IntegrationTests.Fakes;

public class FakeCurrentUserService : ICurrentUserService
{
    public string? UserId { get; set; } = Guid.NewGuid().ToString();
    public Guid? TenantId { get; set; }
    public string? UserType { get; set; } = "Tenant";
    public IReadOnlyList<string> Roles { get; set; } = new[] { "TenantOwner" };
    public string? AccessToken { get; set; }
}
