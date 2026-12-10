using System.Text.Json;
using System.Text.RegularExpressions;

namespace MedicalManager.Data;

public sealed record PharmacyChainOption(string Key, string Label, string SearchName, string? AlternateSearchName, string NetworkName)
{
    public static readonly PharmacyChainOption Cvs = new(
        "CVS", "CVS", "CVS", null, "CVS/pharmacy");

    public static readonly PharmacyChainOption Costco = new(
        "Costco", "Costco", "COSTCO", null, "Costco Pharmacy");

    public static readonly PharmacyChainOption Walmart = new(
        "Walmart", "Walmart", "WALMART", "WAL-MART", "Walmart Pharmacy");

    public static readonly PharmacyChainOption Walgreens = new(
        "Walgreens", "Walgreens", "WALGREEN", null, "Walgreens Drug Store");

    public static readonly IReadOnlyList<PharmacyChainOption> All = [Cvs, Costco, Walmart, Walgreens];

    public static PharmacyChainOption? Find(string? key) =>
        All.FirstOrDefault(chain => string.Equals(chain.Key, key?.Trim(), StringComparison.OrdinalIgnoreCase));

    public string RouteNote => Key switch
    {
        "CVS" => "Retail stores are listed as CVS/pharmacy. CVS Caremark mail order (NCPDP 0322038) is a different pharmacy and is not used here.",
        "Walgreens" => "Stores are listed as Walgreens Drug Store. The public Walgreens refill API cannot accept a new prescription.",
        "Walmart" => "Stores are listed as Walmart Pharmacy, including locations filed under Wal-Mart.",
        "Costco" => "Stores are listed as Costco Pharmacy.",
        _ => ""
    };
}

public sealed record PharmacyStore(
    string Name,
    string Npi,
    string AddressLine,
    string City,
    string State,
    string PostalCode,
    string? Phone,
    string? Fax)
{
    public string Label
    {
        get
        {
            var place = string.Join(", ", new[] { City, State }.Where(part => !string.IsNullOrWhiteSpace(part)));
            return string.IsNullOrWhiteSpace(place) ? Name : $"{Name}, {place}";
        }
    }

    public string AddressLineFull
    {
        get
        {
            var street = string.IsNullOrWhiteSpace(AddressLine) ? "" : AddressLine.Trim();
            var region = string.Join(" ", new[] { City, State, PostalCode }.Where(part => !string.IsNullOrWhiteSpace(part)));
            if (string.IsNullOrWhiteSpace(street))
                return region;
            if (string.IsNullOrWhiteSpace(region))
                return street;
            return $"{street}, {region}";
        }
    }
}

public sealed record PharmacySearchResult(IReadOnlyList<PharmacyStore> Stores, string? Error);

public sealed record UsAddressParts(string Line, string City, string State, string PostalCode);

public sealed class PharmacyDirectory(IHttpClientFactory http)
{
    public async Task<PharmacySearchResult> SearchAsync(
        PharmacyChainOption chain,
        string city,
        string state,
        string? postalCode,
        CancellationToken cancellationToken = default)
    {
        var cityName = (city ?? "").Trim();
        var stateCode = (state ?? "").Trim().ToUpperInvariant();
        var zip = Digits(postalCode);
        if (zip.Length >= 5)
            zip = zip[..5];
        else
            zip = "";

        if (cityName.Length < 2)
            return new PharmacySearchResult([], "Enter the city where the patient wants to pick up the prescription.");
        if (stateCode.Length != 2 || stateCode.Any(ch => !char.IsLetter(ch)))
            return new PharmacySearchResult([], "Enter the two-letter state.");

        try
        {
            var primary = await QueryAsync(chain.SearchName, cityName.ToUpperInvariant(), stateCode, zip, cancellationToken);
            var stores = primary;
            if (!string.IsNullOrWhiteSpace(chain.AlternateSearchName))
            {
                var alternate = await QueryAsync(chain.AlternateSearchName, cityName.ToUpperInvariant(), stateCode, zip, cancellationToken);
                stores = primary.Concat(alternate).ToList();
            }

            var distinct = stores
                .GroupBy(store => store.Npi)
                .Select(group => group.First())
                .Where(store => store.State.Equals(stateCode, StringComparison.OrdinalIgnoreCase))
                .Where(store => NameMatches(chain, store.Name))
                .ToList();

            var inCity = distinct
                .Where(store => store.City.Equals(cityName, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (inCity.Count > 0)
                distinct = inCity;

            distinct = distinct
                .OrderBy(store => store.Name, StringComparer.OrdinalIgnoreCase)
                .Take(12)
                .ToList();

            if (distinct.Count == 0)
            {
                return new PharmacySearchResult(
                    [],
                    $"No {chain.Label} pharmacy was found in {cityName}, {stateCode}. Check the city and state. A prescription is sent to one store, and that store has to be listed in the national pharmacy directory.");
            }

            return new PharmacySearchResult(distinct, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return new PharmacySearchResult([], "The pharmacy directory did not respond. Try again in a moment.");
        }
    }

    public async Task<PharmacyStore?> GetByNpiAsync(string npi, CancellationToken cancellationToken = default)
    {
        if (!NpiRules.IsValid(npi))
            return null;

        try
        {
            var client = http.CreateClient("Nppes");
            using var response = await client.GetAsync(
                "api/?version=2.1&number=" + Uri.EscapeDataString(npi.Trim()),
                cancellationToken);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            if (!document.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
                return null;

            foreach (var item in results.EnumerateArray())
            {
                if (TryReadStore(item, out var store))
                    return store;
            }

            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return null;
        }
    }

    public static bool MatchesChain(PharmacyChainOption chain, string name) => NameMatches(chain, name);

    private async Task<List<PharmacyStore>> QueryAsync(
        string organizationName,
        string city,
        string state,
        string zip,
        CancellationToken cancellationToken)
    {
        var client = http.CreateClient("Nppes");
        var query = new List<string>
        {
            "version=2.1",
            "enumeration_type=NPI-2",
            "taxonomy_description=Pharmacy",
            "limit=20",
            $"organization_name={Uri.EscapeDataString(organizationName + "*")}",
            $"state={Uri.EscapeDataString(state)}",
            $"city={Uri.EscapeDataString(city)}"
        };
        if (zip.Length == 5)
            query.Add($"postal_code={zip}");

        using var response = await client.GetAsync("api/?" + string.Join("&", query), cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        if (!document.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            return [];

        var stores = new List<PharmacyStore>();
        foreach (var item in results.EnumerateArray())
            if (TryReadStore(item, out var store))
                stores.Add(store);
        return stores;
    }

    private static bool TryReadStore(JsonElement item, out PharmacyStore store)
    {
        store = null!;
        var npi = item.TryGetProperty("number", out var number) ? number.GetString() : null;
        if (!NpiRules.IsValid(npi))
            return false;

        if (!item.TryGetProperty("basic", out var basic))
            return false;
        var status = basic.TryGetProperty("status", out var statusElement) ? statusElement.GetString() : "A";
        if (!string.IsNullOrWhiteSpace(status) && !status.Equals("A", StringComparison.OrdinalIgnoreCase))
            return false;

        var name = basic.TryGetProperty("organization_name", out var org) ? org.GetString() : null;
        if (string.IsNullOrWhiteSpace(name))
            return false;
        if (Excluded(name))
            return false;
        if (!HasPharmacyTaxonomy(item))
            return false;

        if (!item.TryGetProperty("addresses", out var addresses) || addresses.ValueKind != JsonValueKind.Array)
            return false;

        JsonElement? location = null;
        foreach (var address in addresses.EnumerateArray())
        {
            var purpose = address.TryGetProperty("address_purpose", out var purposeElement) ? purposeElement.GetString() : null;
            if (string.Equals(purpose, "LOCATION", StringComparison.OrdinalIgnoreCase))
            {
                location = address;
                break;
            }

            location ??= address;
        }

        if (location is null)
            return false;

        var chosen = location.Value;
        var line1 = Text(chosen, "address_1");
        var line2 = Text(chosen, "address_2");
        var line = string.Join(", ", new[] { line1, line2 }.Where(part => !string.IsNullOrWhiteSpace(part)));
        var city = Text(chosen, "city");
        var state = Text(chosen, "state").ToUpperInvariant();
        var postal = FormatPostal(Text(chosen, "postal_code"));
        store = new PharmacyStore(
            name.Trim(),
            npi!.Trim(),
            line,
            ToTitle(city),
            state,
            postal,
            Text(chosen, "telephone_number"),
            BlankToNull(Text(chosen, "fax_number")));
        return !string.IsNullOrWhiteSpace(store.City) && store.State.Length == 2;
    }

    private static bool HasPharmacyTaxonomy(JsonElement item)
    {
        if (!item.TryGetProperty("taxonomies", out var taxonomies) || taxonomies.ValueKind != JsonValueKind.Array)
            return false;

        foreach (var taxonomy in taxonomies.EnumerateArray())
        {
            var desc = taxonomy.TryGetProperty("desc", out var descElement) ? descElement.GetString() : null;
            if (!string.IsNullOrWhiteSpace(desc) && desc.Contains("Pharmacy", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static bool NameMatches(PharmacyChainOption chain, string name)
    {
        var token = chain.Key.Equals("Walgreens", StringComparison.OrdinalIgnoreCase) ? "WALGREEN" : chain.SearchName;
        if (name.Contains(token, StringComparison.OrdinalIgnoreCase))
            return true;
        return !string.IsNullOrWhiteSpace(chain.AlternateSearchName)
            && name.Contains(chain.AlternateSearchName, StringComparison.OrdinalIgnoreCase);
    }

    private static bool Excluded(string name) =>
        name.Contains("CAREMARK", StringComparison.OrdinalIgnoreCase)
        || name.Contains("MINUTECLINIC", StringComparison.OrdinalIgnoreCase)
        || name.Contains("DISTRIBUTION", StringComparison.OrdinalIgnoreCase)
        || name.Contains("WAREHOUSE", StringComparison.OrdinalIgnoreCase);

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim() ?? ""
            : "";

    private static string? BlankToNull(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string FormatPostal(string value)
    {
        var digits = Digits(value);
        if (digits.Length == 9)
            return $"{digits[..5]}-{digits[5..]}";
        if (digits.Length >= 5)
            return digits[..5];
        return value.Trim();
    }

    private static string ToTitle(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "";
        var lower = value.Trim().ToLowerInvariant();
        return string.Join(' ', lower.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Length == 1 ? part.ToUpperInvariant() : char.ToUpperInvariant(part[0]) + part[1..]));
    }

    private static string Digits(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "" : new string(value.Where(char.IsDigit).ToArray());
}

public static partial class UsAddress
{
    private static readonly Regex Pattern = new(
        @",\s*(?<city>[A-Za-z][A-Za-z .'-]*?),\s*(?<state>[A-Za-z]{2})\s+(?<zip>\d{5})(?:-?(?<plus>\d{4}))?\s*$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static UsAddressParts? TryParse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var text = raw.Replace('\r', ' ').Replace('\n', ' ').Trim();
        var match = Pattern.Match(text);
        if (!match.Success)
            return null;

        var line = text[..match.Index].Trim().TrimEnd(',').Trim();
        if (line.Length < 2)
            return null;

        var zip = match.Groups["zip"].Value;
        if (match.Groups["plus"].Success)
            zip += "-" + match.Groups["plus"].Value;

        return new UsAddressParts(
            line,
            match.Groups["city"].Value.Trim(),
            match.Groups["state"].Value.ToUpperInvariant(),
            zip);
    }
}

public static class NpiRules
{
    public static bool IsValid(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var npi = value.Trim();
        if (npi.Length != 10 || npi.Any(ch => !char.IsDigit(ch)))
            return false;

        const string prefix = "80840";
        var digits = prefix + npi;
        var sum = 0;
        var alternate = false;
        for (var i = digits.Length - 1; i >= 0; i--)
        {
            var n = digits[i] - '0';
            if (alternate)
            {
                n *= 2;
                if (n > 9)
                    n -= 9;
            }

            sum += n;
            alternate = !alternate;
        }

        return sum % 10 == 0;
    }
}
