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
}