using System.Net.Http.Headers;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using MedicalManager.Components.Account;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MedicalManager.Data;

public sealed record PrescriptionDraft(
    string Npi,
    string City,
    string State,
    string PostalCode,
    string? ElectronicBlock);

public sealed class PrescriptionDispatchService(
    IDbContextFactory<ApplicationDbContext> dbFactory,
    UserManager<ApplicationUser> users,
    IAppEmailSender email,
    PharmacyDirectory directory,
    IHttpClientFactory http,
    IOptions<EPrescribeOptions> ePrescribe,
    HealthRecordService records,
    ILogger<PrescriptionDispatchService> logger)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public bool ElectronicDeliveryConfigured => ePrescribe.Value.IsConfigured;

    public async Task<PrescriptionDraft> PrepareAsync(string doctorUserId, string patientUserId, int medicationId)
    {
        var blocked = new PrescriptionDraft("", "", "", "", "The prescription could not be opened.");
        var loaded = await LoadAsync(doctorUserId, patientUserId, medicationId);
        if (loaded.Error is not null || loaded.Facts is null)
            return blocked with { ElectronicBlock = loaded.Error?.Message ?? blocked.ElectronicBlock };

        var facts = loaded.Facts;
        var npi = NpiRules.IsValid(facts.Doctor.Npi) ? facts.Doctor.Npi!.Trim() : "";
        var address = UsAddress.TryParse(facts.Profile?.HomeAddress);
        if (!facts.Medication.IsActive)
        {
            return new PrescriptionDraft(npi, address?.City ?? "", address?.State ?? "", address?.PostalCode ?? "",
                "This medication is marked as not currently taking, so it cannot be sent.");
        }

        var missing = new List<string>();
        if (facts.Profile?.DateOfBirth is null)
            missing.Add("date of birth");
        if (address is null)
            missing.Add("home address with street, city, state, and ZIP");

        string? block = null;
        if (missing.Count > 0)
        {
            block = "Electronic send needs the patient's " + string.Join(" and ", missing)
                + " on the profile. You can still send the prescription by email.";
        }

        return new PrescriptionDraft(
            npi,
            address?.City ?? "",
            address?.State ?? "",
            address?.PostalCode ?? "",
            block);
    }

    public async Task<PharmacySearchResult> SearchPharmaciesAsync(
        string doctorUserId,
        string chainKey,
        string city,
        string state,
        string? postalCode,
        CancellationToken cancellationToken = default)
    {
        var chain = PharmacyChainOption.Find(chainKey);
        if (chain is null)
            return new PharmacySearchResult([], "Choose CVS, Costco, Walmart, or Walgreens.");

        var doctor = await users.FindByIdAsync(doctorUserId);
        if (doctor is null || !await users.IsInRoleAsync(doctor, AppRoles.Doctor))
            return new PharmacySearchResult([], "Only a doctor can look up a pharmacy.");

        return await directory.SearchAsync(chain, city, state, postalCode, cancellationToken);
    }

    public async Task<PrescriptionSendResult> SendByEmailAsync(
        string doctorUserId,
        string patientUserId,
        int medicationId,
        string toAddress,
        int daysSupply,
        int refills,
        bool dispenseAsWritten)
    {
        var to = (toAddress ?? "").Trim();
        if (!IsEmail(to))
            return new PrescriptionSendResult(false, "Enter a valid email address.");
        if (SupplyError(daysSupply, refills) is string supply)
            return new PrescriptionSendResult(false, supply);

        var loaded = await LoadAsync(doctorUserId, patientUserId, medicationId);
        if (loaded.Error is not null)
            return loaded.Error;

        var facts = loaded.Facts!;
        if (!facts.Medication.IsActive)
            return new PrescriptionSendResult(false, "This medication is marked as not currently taking. Nothing was sent.");
        if (!email.IsConfigured)
        {
            logger.LogWarning("Email is not configured. A doctor prescription was not sent.");
            return new PrescriptionSendResult(false, "Email is not configured, so the prescription was not sent.");
        }

        var issued = DateTime.Now;
        var document = BuildDocument(facts, issued, daysSupply, refills, dispenseAsWritten, npi: facts.Doctor.Npi, delivery:
            "Deliver this prescription only for the patient named above.");
        var (html, plain) = EmailTemplates.DoctorPrescription(document);
        var subject = Subject(facts.Doctor);

        try
        {
            var delivered = await email.TrySendPrescriptionAsync(to, html, plain, subject: subject);
            if (!delivered)
                return new PrescriptionSendResult(false, "Email is not configured, so the prescription was not sent.");
        }
        catch (Exception)
        {
            logger.LogError("A doctor prescription email could not be sent.");
            await RememberAsync(facts, "Email", null, to, null, false, "The prescription email could not be sent.");
            return new PrescriptionSendResult(false, "The prescription could not be sent. Nothing was delivered.");
        }

        var copyNote = await CopyDoctorAsync(facts.Doctor, to, html, plain, subject);
        await RememberAsync(facts, "Email", null, to, null, true, "Emailed. " + copyNote);
        await WriteHistoryAsync(facts, MedicationHistoryText.PrescriptionEmailed());
        return new PrescriptionSendResult(true, "Sent to " + to + ". " + copyNote);
    }

    public async Task<PrescriptionSendResult> SendElectronicAsync(
        string doctorUserId,
        string patientUserId,
        int medicationId,
        string chainKey,
        string pharmacyNpi,
        string prescriberNpi,
        int daysSupply,
        int refills,
        bool dispenseAsWritten,
        CancellationToken cancellationToken = default)
    {
        var chain = PharmacyChainOption.Find(chainKey);
        if (chain is null)
            return new PrescriptionSendResult(false, "Choose CVS, Costco, Walmart, or Walgreens.");
        if (SupplyError(daysSupply, refills) is string supply)
            return new PrescriptionSendResult(false, supply);

        var npi = (prescriberNpi ?? "").Trim();
        if (!NpiRules.IsValid(npi))
            return new PrescriptionSendResult(false, "Enter the prescriber's 10-digit NPI.");

        var loaded = await LoadAsync(doctorUserId, patientUserId, medicationId);
        if (loaded.Error is not null)
            return loaded.Error;

        var facts = loaded.Facts!;
        if (!facts.Medication.IsActive)
            return new PrescriptionSendResult(false, "This medication is marked as not currently taking. Nothing was sent.");
        if (facts.Profile?.DateOfBirth is not DateOnly birthDate)
            return new PrescriptionSendResult(false, "The patient date of birth is not on file. Nothing was sent.");

        var patientAddress = UsAddress.TryParse(facts.Profile.HomeAddress);
        if (patientAddress is null)
            return new PrescriptionSendResult(false, "The patient home address needs a street, city, state, and ZIP. Nothing was sent.");

        PharmacyStore? store;
        try
        {
            store = await directory.GetByNpiAsync(pharmacyNpi, cancellationToken);
        }
        catch (Exception)
        {
            return new PrescriptionSendResult(false, "The pharmacy directory did not respond. Nothing was sent.");
        }

        if (store is null)
            return new PrescriptionSendResult(false, "That pharmacy is not in the national directory. Nothing was sent.");
        if (!PharmacyDirectory.MatchesChain(chain, store.Name))
            return new PrescriptionSendResult(false, $"That pharmacy is not a {chain.Label} store. Nothing was sent.");

        await RememberNpiAsync(facts.Doctor, npi);

        var issued = DateTime.Now;
        var clinic = UsAddress.TryParse(facts.Doctor.ClinicAddress);
        var (prescriberFirst, prescriberLast) = SplitName(facts.Doctor.DisplayName);
        var (patientFirst, patientLast) = SplitName(facts.Patient.DisplayName);
        var draft = new NewRxDraft(
            Guid.NewGuid().ToString("N"),
            issued.ToUniversalTime(),
            string.IsNullOrWhiteSpace(ePrescribe.Value.SenderId) ? null : ePrescribe.Value.SenderId.Trim(),
            chain,
            store,
            prescriberFirst,
            prescriberLast,
            npi,
            clinic?.Line ?? Blank(facts.Doctor.ClinicAddress),
            clinic?.City ?? "",
            clinic?.State ?? "",
            clinic?.PostalCode ?? "",
            facts.Doctor.PhoneNumber,
            patientFirst,
            patientLast,
            Gender(facts.Profile.Sex),
            birthDate,
            patientAddress.Line,
            patientAddress.City,
            patientAddress.State,
            patientAddress.PostalCode,
            FirstPhone(facts.Profile, facts.Patient),
            Drug(facts.Medication),
            facts.Sig,
            daysSupply,
            refills,
            dispenseAsWritten);

        var script = ScriptNewRx.Write(draft);
        if (!ePrescribe.Value.IsConfigured)
        {
            var waiting = NotConfigured(chain, store);
            await RememberAsync(facts, "Electronic", chain.Key, store.Label, store.Npi, false, waiting);
            return new PrescriptionSendResult(false, waiting);
        }

        string? reference;
        try
        {
            reference = await PostGatewayAsync(chain, store, npi, script, cancellationToken);
        }
        catch (InvalidOperationException ex)
        {
            var detail = string.IsNullOrWhiteSpace(ex.Message)
                ? "The e-prescribe gateway did not accept the prescription."
                : ex.Message.Trim();
            logger.LogError("An electronic prescription was rejected by the gateway.");
            await RememberAsync(facts, "Electronic", chain.Key, store.Label, store.Npi, false, detail);
            return new PrescriptionSendResult(false, detail + " Nothing was delivered to " + store.Label + ".");
        }
        catch (Exception)
        {
            logger.LogError("An electronic prescription could not be delivered.");
            await RememberAsync(facts, "Electronic", chain.Key, store.Label, store.Npi, false, "The e-prescribe gateway did not accept the prescription.");
            return new PrescriptionSendResult(false, "The e-prescribe gateway did not accept the prescription. Nothing was delivered to " + store.Label + ".");
        }

        var document = BuildDocument(facts, issued, daysSupply, refills, dispenseAsWritten, npi, "Transmitted electronically to " + store.Label + ".");
        var (html, plain) = EmailTemplates.DoctorPrescription(document);
        var copyNote = await CopyDoctorAsync(facts.Doctor, "", html, plain, Subject(facts.Doctor));
        var message = "Sent electronically to " + store.Label + ".";
        if (!string.IsNullOrWhiteSpace(reference))
            message += " Reference " + reference + ".";
        message += " " + copyNote;
        await RememberAsync(facts, "Electronic", chain.Key, store.Label, store.Npi, true, message);
        await WriteHistoryAsync(facts, MedicationHistoryText.PrescriptionElectronic(store.Label));
        return new PrescriptionSendResult(true, message.Trim());
    }

    private async Task<string?> PostGatewayAsync(
        PharmacyChainOption chain,
        PharmacyStore store,
        string prescriberNpi,
        string script,
        CancellationToken cancellationToken)
    {
        var options = ePrescribe.Value;
        var payload = new
        {
            messageType = "NewRx",
            standard = "NCPDP_SCRIPT_2017071",
            chain = chain.Key,
            networkName = chain.NetworkName,
            senderId = options.SenderId,
            prescriberNpi,
            pharmacy = new
            {
                name = store.Name,
                npi = store.Npi,
                ncpdpId = (string?)null,
                address = store.AddressLineFull,
                city = store.City,
                state = store.State,
                postalCode = store.PostalCode,
                phone = store.Phone,
                fax = store.Fax
            },
            script
        };

        var client = http.CreateClient("EPrescribe");
        using var request = new HttpRequestMessage(HttpMethod.Post, options.GatewayUrl!.Trim())
        {
            Content = new StringContent(JsonSerializer.Serialize(payload, JsonOptions), Encoding.UTF8, "application/json")
        };
        if (!string.IsNullOrWhiteSpace(options.ApiKey))
        {
            var key = options.ApiKey.Trim();
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            request.Headers.TryAddWithoutValidation("X-Api-Key", key);
        }

        using var response = await client.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (body.Length > 2000)
            body = body[..2000];
        if (!response.IsSuccessStatusCode)
        {
            logger.LogError("The e-prescribe gateway returned {StatusCode}.", (int)response.StatusCode);
            var detail = GatewayDetail(body);
            throw new InvalidOperationException(detail ?? "The e-prescribe gateway rejected the prescription.");
        }

        return GatewayDetail(body);
    }

    private static string? GatewayDetail(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return null;

        try
        {
            using var document = JsonDocument.Parse(body);
            foreach (var name in new[] { "message", "detail", "reference", "erxId", "id", "status" })
            {
                if (document.RootElement.TryGetProperty(name, out var property)
                    && property.ValueKind == JsonValueKind.String)
                {
                    var text = property.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(text) && text.Length <= 180)
                        return text;
                }
            }
        }
        catch (JsonException)
        {
            return null;
        }

        return null;
    }

    private static string NotConfigured(PharmacyChainOption chain, PharmacyStore store)
    {
        var extra = string.IsNullOrWhiteSpace(chain.RouteNote) ? "" : " " + chain.RouteNote;
        return "Nothing was sent to " + store.Label
            + ". " + chain.Label
            + " receives a new prescription only as an NCPDP SCRIPT NewRx on the Surescripts network, addressed to that one store. "
            + "There is no public website that accepts this prescriber order."
            + extra
            + " Medical Manager prepared the NewRx for NPI " + store.Npi
            + ". Set EPrescribe:GatewayUrl to this clinic's Surescripts connection, such as DoseSpot, DrFirst, Photon, or ScriptSure, and send again.";
    }

    private async Task<(OrderFacts? Facts, PrescriptionSendResult? Error)> LoadAsync(
        string doctorUserId,
        string patientUserId,
        int medicationId)
    {
        if (string.IsNullOrWhiteSpace(doctorUserId) || string.IsNullOrWhiteSpace(patientUserId) || medicationId <= 0)
            return (null, new PrescriptionSendResult(false, "The prescription could not be sent."));

        var doctor = await users.FindByIdAsync(doctorUserId);
        if (doctor is null || !await users.IsInRoleAsync(doctor, AppRoles.Doctor))
            return (null, new PrescriptionSendResult(false, "Only a doctor can send a prescription."));

        await using var db = await dbFactory.CreateDbContextAsync();
        var medication = await db.Medications.AsNoTracking()
            .Include(item => item.Schedules)
            .FirstOrDefaultAsync(item => item.Id == medicationId && item.UserId == patientUserId);
        if (medication is null)
            return (null, new PrescriptionSendResult(false, "That medication is not on this chart."));

        var patient = await db.Users.AsNoTracking().FirstOrDefaultAsync(user => user.Id == patientUserId);
        if (patient is null)
            return (null, new PrescriptionSendResult(false, "The prescription could not be sent."));

        var profile = await db.PatientProfiles.AsNoTracking().FirstOrDefaultAsync(item => item.UserId == patientUserId);
        return (new OrderFacts(medication, doctor, patient, profile, BuildSig(medication)), null);
    }

    private async Task<string> CopyDoctorAsync(ApplicationUser doctor, string alreadySentTo, string html, string plain, string subject)
    {
        var doctorEmail = doctor.Email?.Trim();
        if (string.IsNullOrWhiteSpace(doctorEmail))
            return "Your account has no email address, so a copy was not sent to you.";
        if (!string.IsNullOrWhiteSpace(alreadySentTo)
            && string.Equals(doctorEmail, alreadySentTo, StringComparison.OrdinalIgnoreCase))
            return "That address is also your account email, so you already have the copy.";
        if (!email.IsConfigured)
            return "A copy could not be sent to you because email is not configured.";

        try
        {
            var copy = await email.TrySendPrescriptionAsync(doctorEmail, html, plain, subject: subject);
            return copy
                ? "A copy was sent to you."
                : "A copy could not be sent to you because email is not configured.";
        }
        catch (Exception)
        {
            logger.LogError("The prescriber copy of a prescription could not be sent.");
            return "The copy to you could not be sent.";
        }
    }

    private async Task RememberNpiAsync(ApplicationUser doctor, string npi)
    {
        if (string.Equals(doctor.Npi?.Trim(), npi, StringComparison.Ordinal))
            return;

        doctor.Npi = npi;
        var updated = await users.UpdateAsync(doctor);
        if (!updated.Succeeded)
            logger.LogWarning("The prescriber NPI could not be saved on the doctor profile.");
    }

    private async Task RememberAsync(
        OrderFacts facts,
        string channel,
        string? chain,
        string destination,
        string? pharmacyNpi,
        bool sent,
        string detail)
    {
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            db.PrescriptionDispatches.Add(new PrescriptionDispatch
            {
                MedicationId = facts.Medication.Id,
                PatientUserId = facts.Patient.Id,
                DoctorUserId = facts.Doctor.Id,
                Channel = channel,
                Chain = chain,
                Destination = Cap(destination, 300),
                PharmacyNpi = pharmacyNpi,
                Sent = sent,
                Detail = Cap(detail, 500),
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }
        catch (Exception)
        {
            logger.LogError("A prescription send could not be recorded.");
        }
    }

    private async Task WriteHistoryAsync(OrderFacts facts, string summary)
    {
        try
        {
            var actor = string.IsNullOrWhiteSpace(facts.Doctor.DisplayName) ? "Doctor" : facts.Doctor.DisplayName.Trim();
            if (actor.Length > 120)
                actor = actor[..120];
            await records.AddMedicationChangeAsync(new MedicationChange
            {
                MedicationId = facts.Medication.Id,
                PatientUserId = facts.Patient.Id,
                ActorUserId = facts.Doctor.Id,
                ActorName = actor,
                Summary = summary
            });
        }
        catch (Exception)
        {
            logger.LogError("The prescription was sent, and the medication history could not be updated.");
        }
    }

    private static DoctorPrescriptionDocument BuildDocument(
        OrderFacts facts,
        DateTime issued,
        int daysSupply,
        int refills,
        bool dispenseAsWritten,
        string? npi,
        string delivery)
    {
        var license = License(facts.Doctor);
        return new DoctorPrescriptionDocument(
            $"MM-{facts.Medication.Id}-{issued:yyyyMMddHHmmss}",
            issued.ToString("MMMM d, yyyy h:mm tt"),
            Blank(facts.Doctor.DisplayName),
            Blank(facts.Doctor.Specialty),
            Blank(facts.Doctor.ClinicAddress),
            Blank(facts.Doctor.PhoneNumber),
            license,
            NpiRules.IsValid(npi) ? npi!.Trim() : "Not on file",
            Blank(facts.Patient.DisplayName),
            Blank(facts.Profile?.HomeAddress),
            facts.Profile?.DateOfBirth?.ToString("MMMM d, yyyy") ?? "Not on file",
            Blank(facts.Profile?.Sex),
            Blank(FirstPhone(facts.Profile, facts.Patient)),
            facts.Medication.Name.Trim(),
            Blank(facts.Medication.Dosage),
            facts.Sig,
            string.IsNullOrWhiteSpace(facts.Medication.Purpose) ? "" : facts.Medication.Purpose.Trim(),
            $"{daysSupply}-day supply",
            daysSupply.ToString(),
            refills.ToString(),
            facts.Medication.StartDate.ToString("MMMM d, yyyy"),
            string.IsNullOrWhiteSpace(facts.Medication.Notes) ? "" : facts.Medication.Notes.Trim(),
            dispenseAsWritten ? "Dispense as written" : "Substitution allowed",
            delivery);
    }

    private static string BuildSig(Medication medication)
    {
        var directions = new List<string>();
        var dose = medication.Dosage?.Trim();
        var time = MedicationHistoryText.TimeLabel(medication.Frequency, medication.Days, medication.Schedules);
        if (!string.IsNullOrWhiteSpace(dose) && !string.IsNullOrWhiteSpace(time) && time != "Not set")
            directions.Add($"{dose}, {time}");
        else if (!string.IsNullOrWhiteSpace(dose))
            directions.Add(dose);
        else if (!string.IsNullOrWhiteSpace(time) && time != "Not set")
            directions.Add(time);

        if (!string.IsNullOrWhiteSpace(medication.Purpose))
            directions.Add(medication.Purpose.Trim());
        if (!string.IsNullOrWhiteSpace(medication.Notes))
            directions.Add(medication.Notes.Trim());

        if (directions.Count == 0)
            return "Use as directed.";

        var sig = string.Join(". ", directions);
        return sig.EndsWith('.') ? sig : sig + ".";
    }

    private static string Drug(Medication medication)
    {
        var name = medication.Name.Trim();
        var dose = medication.Dosage?.Trim();
        return string.IsNullOrWhiteSpace(dose) ? name : $"{name} {dose}";
    }

    private static string Subject(ApplicationUser doctor)
    {
        var name = string.IsNullOrWhiteSpace(doctor.DisplayName) ? "your doctor" : doctor.DisplayName.Trim();
        var subject = "Prescription from " + name;
        return subject.Length <= 120 ? subject : subject[..120];
    }

    private static string? SupplyError(int daysSupply, int refills)
    {
        if (daysSupply < 1 || daysSupply > 365)
            return "Enter a days supply from 1 to 365.";
        if (refills < 0 || refills > 99)
            return "Enter refills from 0 to 99.";
        return null;
    }

    private static (string First, string Last) SplitName(string? full)
    {
        var cleaned = (full ?? "").Trim();
        if (cleaned.StartsWith("Dr.", StringComparison.OrdinalIgnoreCase))
            cleaned = cleaned[3..].Trim();
        else if (cleaned.StartsWith("Dr ", StringComparison.OrdinalIgnoreCase))
            cleaned = cleaned[3..].Trim();

        var parts = cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return ("NFN", "Unknown");
        if (parts.Length == 1)
            return ("NFN", parts[0]);
        return (string.Join(' ', parts[..^1]), parts[^1]);
    }

    private static string Gender(string? sex)
    {
        if (string.IsNullOrWhiteSpace(sex))
            return "U";
        if (sex.Trim().StartsWith('M') || sex.Trim().StartsWith('m'))
            return "M";
        if (sex.Trim().StartsWith('F') || sex.Trim().StartsWith('f'))
            return "F";
        return "U";
    }

    private static string? FirstPhone(PatientProfile? profile, ApplicationUser patient) =>
        string.IsNullOrWhiteSpace(profile?.Phone) ? patient.PhoneNumber : profile.Phone;

    private static string Blank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "Not on file" : value.Trim();

    private static string License(ApplicationUser doctor)
    {
        var state = doctor.LicenseState?.Trim();
        var number = doctor.LicenseNumber?.Trim();
        if (string.IsNullOrWhiteSpace(state) && string.IsNullOrWhiteSpace(number))
            return "Not on file";
        if (string.IsNullOrWhiteSpace(state))
            return number!;
        if (string.IsNullOrWhiteSpace(number))
            return state!;
        return $"{state} {number}";
    }

    private static string Cap(string value, int max)
    {
        var text = (value ?? "").Trim();
        if (text.Length == 0)
            return "—";
        return text.Length <= max ? text : text[..max];
    }

    private static bool IsEmail(string value)
    {
        try
        {
            var address = new MailAddress(value);
            return address.Address.Contains('@', StringComparison.Ordinal)
                && !address.Address.StartsWith('@');
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private sealed record OrderFacts(
        Medication Medication,
        ApplicationUser Doctor,
        ApplicationUser Patient,
        PatientProfile? Profile,
        string Sig);
}
