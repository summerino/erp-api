namespace ERP.Web.API.Model.Auth;

public class JwtConfig
{
    public string Secret { get; set; }

    public string Issuer { get; set; }

    public int ExpiresInMinute { get; set; }

    public int MobileExpiresInMinute { get; set; }

    // Set from Demo:Username. Exempt from the one-session-per-user rule so many visitors can share the demo login.
    public string SharedUsername { get; set; }

    public bool IsShared(string username) =>
        !string.IsNullOrEmpty(SharedUsername) && SharedUsername == username;

    // The demo mobile accounts, shared the same way. Only on the demo (when Demo:Username is set).
    public string[] SharedMobileUsernames =>
        string.IsNullOrEmpty(SharedUsername) ? [] : ERP.Web.API.Domain.Services.DemoSeed.MobileUsernames;

    public bool IsSharedMobile(string username) => SharedMobileUsernames.Contains(username);
}