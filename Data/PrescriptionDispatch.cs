namespace MedicalManager.Data;

public class PrescriptionDispatch
{
    public int Id { get; set; }

    public int MedicationId { get; set; }

    public string PatientUserId { get; set; } = string.Empty;

    public string DoctorUserId { get; set; } = string.Empty;

    /// <summary>Email or Electronic.</summary>
    public string Channel { get; set; } = string.Empty;

    public string? Chain { get; set; }

    public string Destination { get; set; } = string.Empty;

    public string? PharmacyNpi { get; set; }

    public bool Sent { get; set; }

    public string Detail { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
