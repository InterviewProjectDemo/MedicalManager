using System.Globalization;
using System.Text;
using System.Xml;

namespace MedicalManager.Data;

public sealed record NewRxDraft(
    string MessageId,
    DateTime IssuedUtc,
    string? SenderId,
    PharmacyChainOption Chain,
    PharmacyStore Store,
    string PrescriberFirst,
    string PrescriberLast,
    string PrescriberNpi,
    string ClinicLine,
    string ClinicCity,
    string ClinicState,
    string ClinicPostal,
    string? PrescriberPhone,
    string PatientFirst,
    string PatientLast,
    string Gender,
    DateOnly BirthDate,
    string PatientLine,
    string PatientCity,
    string PatientState,
    string PatientPostal,
    string? PatientPhone,
    string DrugDescription,
    string Sig,
    int DaysSupply,
    int Refills,
    bool DispenseAsWritten);

public static class ScriptNewRx
{
    private const string Ns = "http://www.ncpdp.org/schema/SCRIPT";

    public static string Write(NewRxDraft draft)
    {
        var settings = new XmlWriterSettings
        {
            OmitXmlDeclaration = false,
            Encoding = new UTF8Encoding(false),
            Indent = true
        };
        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, settings))
        {
            writer.WriteStartElement("Message", Ns);
            writer.WriteAttributeString("DatatypesVersion", "20170715");
            writer.WriteAttributeString("TransportVersion", "20170715");
            writer.WriteAttributeString("TransactionDomain", "SCRIPT");
            writer.WriteAttributeString("TransactionVersion", "20170715");
            writer.WriteAttributeString("StructuresVersion", "20170715");
            writer.WriteAttributeString("ECLVersion", "20170715");

            writer.WriteStartElement("Header", Ns);
            writer.WriteStartElement("To", Ns);
            writer.WriteAttributeString("Qualifier", "ZZ");
            writer.WriteString(draft.Store.Npi);
            writer.WriteEndElement();
            writer.WriteStartElement("From", Ns);
            writer.WriteAttributeString("Qualifier", string.IsNullOrWhiteSpace(draft.SenderId) ? "ZZ" : "D");
            writer.WriteString(string.IsNullOrWhiteSpace(draft.SenderId) ? draft.PrescriberNpi : draft.SenderId.Trim());
            writer.WriteEndElement();
            writer.WriteElementString("MessageID", Ns, draft.MessageId);
            writer.WriteElementString("SentTime", Ns, draft.IssuedUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
            writer.WriteStartElement("SenderSoftware", Ns);
            writer.WriteElementString("SenderSoftwareDeveloper", Ns, "Medical Manager");
            writer.WriteElementString("SenderSoftwareProduct", Ns, "Medical Manager");
            writer.WriteElementString("SenderSoftwareVersionRelease", Ns, "1.0");
            writer.WriteEndElement();
            writer.WriteEndElement();

            writer.WriteStartElement("Body", Ns);
            writer.WriteStartElement("NewRx", Ns);
            WritePatient(writer, draft);
            WritePharmacy(writer, draft);
            WritePrescriber(writer, draft);
            WriteMedication(writer, draft);
            writer.WriteEndElement();
            writer.WriteEndElement();
            writer.WriteEndElement();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WritePatient(XmlWriter writer, NewRxDraft draft)
    {
        writer.WriteStartElement("Patient", Ns);
        writer.WriteStartElement("HumanPatient", Ns);
        WriteName(writer, draft.PatientFirst, draft.PatientLast);
        writer.WriteElementString("Gender", Ns, draft.Gender);
        writer.WriteStartElement("DateOfBirth", Ns);
        writer.WriteElementString("Date", Ns, draft.BirthDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        writer.WriteEndElement();
        WriteAddress(writer, draft.PatientLine, draft.PatientCity, draft.PatientState, draft.PatientPostal);
        WritePhone(writer, draft.PatientPhone);
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static void WritePharmacy(XmlWriter writer, NewRxDraft draft)
    {
        writer.WriteStartElement("Pharmacy", Ns);
        writer.WriteStartElement("Identification", Ns);
        writer.WriteElementString("NPI", Ns, draft.Store.Npi);
        writer.WriteEndElement();
        writer.WriteElementString("BusinessName", Ns, Trim(draft.Store.Name, 70));
        WriteAddress(writer, draft.Store.AddressLine, draft.Store.City, draft.Store.State, draft.Store.PostalCode);
        WritePhone(writer, draft.Store.Phone);
        writer.WriteEndElement();
    }

    private static void WritePrescriber(XmlWriter writer, NewRxDraft draft)
    {
        writer.WriteStartElement("Prescriber", Ns);
        writer.WriteStartElement("NonVeterinarian", Ns);
        writer.WriteStartElement("Identification", Ns);
        writer.WriteElementString("NPI", Ns, draft.PrescriberNpi);
        writer.WriteEndElement();
        WriteName(writer, draft.PrescriberFirst, draft.PrescriberLast);
        WriteAddress(writer, draft.ClinicLine, draft.ClinicCity, draft.ClinicState, draft.ClinicPostal);
        WritePhone(writer, draft.PrescriberPhone);
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static void WriteMedication(XmlWriter writer, NewRxDraft draft)
    {
        writer.WriteStartElement("MedicationPrescribed", Ns);
        writer.WriteElementString("DrugDescription", Ns, Trim(draft.DrugDescription, 105));
        writer.WriteStartElement("Quantity", Ns);
        writer.WriteElementString("Value", Ns, draft.DaysSupply.ToString(CultureInfo.InvariantCulture));
        writer.WriteElementString("CodeListQualifier", Ns, "38");
        writer.WriteStartElement("QuantityUnitOfMeasure", Ns);
        writer.WriteElementString("Code", Ns, "C38046");
        writer.WriteEndElement();
        writer.WriteEndElement();
        writer.WriteElementString("DaysSupply", Ns, draft.DaysSupply.ToString(CultureInfo.InvariantCulture));
        writer.WriteStartElement("WrittenDate", Ns);
        writer.WriteElementString("Date", Ns, draft.IssuedUtc.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        writer.WriteEndElement();
        writer.WriteElementString("Substitutions", Ns, draft.DispenseAsWritten ? "1" : "0");
        writer.WriteElementString("NumberOfRefills", Ns, draft.Refills.ToString(CultureInfo.InvariantCulture));
        writer.WriteStartElement("Sig", Ns);
        writer.WriteElementString("SigText", Ns, Trim(draft.Sig, 1000));
        writer.WriteEndElement();
        writer.WriteElementString("Note", Ns, Trim(
            $"{draft.Chain.NetworkName}. Substitution {(draft.DispenseAsWritten ? "not allowed" : "allowed")}. Issued in Medical Manager.",
            210));
        writer.WriteEndElement();
    }

    private static void WriteName(XmlWriter writer, string first, string last)
    {
        writer.WriteStartElement("Name", Ns);
        writer.WriteElementString("LastName", Ns, Trim(last, 35));
        writer.WriteElementString("FirstName", Ns, Trim(first, 35));
        writer.WriteEndElement();
    }

    private static void WriteAddress(XmlWriter writer, string line, string city, string state, string postal)
    {
        writer.WriteStartElement("Address", Ns);
        writer.WriteElementString("AddressLine1", Ns, Trim(string.IsNullOrWhiteSpace(line) ? "Not on file" : line, 40));
        writer.WriteElementString("City", Ns, Trim(string.IsNullOrWhiteSpace(city) ? "NA" : city, 35));
        writer.WriteElementString("StateProvince", Ns, string.IsNullOrWhiteSpace(state) ? "NA" : state.Trim());
        writer.WriteElementString("PostalCode", Ns, string.IsNullOrWhiteSpace(postal) ? "00000" : postal.Trim());
        writer.WriteElementString("CountryCode", Ns, "US");
        writer.WriteEndElement();
    }

    private static void WritePhone(XmlWriter writer, string? phone)
    {
        var digits = new string((phone ?? "").Where(char.IsDigit).ToArray());
        if (digits.Length == 11 && digits.StartsWith('1'))
            digits = digits[1..];
        if (digits.Length != 10)
            return;

        writer.WriteStartElement("CommunicationNumbers", Ns);
        writer.WriteStartElement("PrimaryTelephone", Ns);
        writer.WriteElementString("Number", Ns, digits);
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static string Trim(string value, int max)
    {
        var text = (value ?? "").Trim();
        return text.Length <= max ? text : text[..max];
    }
}
