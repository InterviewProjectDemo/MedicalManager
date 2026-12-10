namespace MedicalManager.Data;

/// <summary>
/// Clinic connection to a Surescripts-certified e-prescribe partner.
/// CVS, Costco, Walmart, and Walgreens receive a new prescription as an NCPDP SCRIPT NewRx
/// for one store. They do not publish a public prescriber API for that message.
/// </summary>
public sealed class EPrescribeOptions
{
    public const string SectionName = "EPrescribe";

    /// <summary>HTTPS endpoint that accepts the NewRx JSON payload and forwards it on Surescripts.</summary>
    public string? GatewayUrl { get; set; }

    public string? ApiKey { get; set; }

    /// <summary>Surescripts SPI for this prescriber or clinic. When empty, the message carries the NPI for the partner to map.</summary>
    public string? SenderId { get; set; }

    public bool IsConfigured =>
        Uri.TryCreate(GatewayUrl?.Trim(), UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps
            || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback));
}
