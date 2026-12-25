namespace Timekeeper.Server.Options;

/// <summary>Optional sign-in with Microsoft Entra ID. Without any value the feature is off.</summary>
public sealed class EntraOptions
{
    public const string Section = TimekeeperOptions.Section + ":Entra";

    public string TenantId { get; set; } = "";

    public string ClientId { get; set; } = "";

    /// <summary>Object id of the only account which may sign in. It gets the data of <see cref="TimekeeperOptions.UserId"/>.</summary>
    public string UserObjectId { get; set; } = "";

    public bool IsEnabled =>
        !(string.IsNullOrWhiteSpace(TenantId) && string.IsNullOrWhiteSpace(ClientId) && string.IsNullOrWhiteSpace(UserObjectId));
}
