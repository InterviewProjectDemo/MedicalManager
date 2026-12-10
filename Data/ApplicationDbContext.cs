using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using MedicalManager.Data.Security;

namespace MedicalManager.Data;

public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
{
    private readonly IPhiProtector _phi;

    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options, IPhiProtector phi)
        : base(options)
    {
        _phi = phi;
    }
    public DbSet<PatientProfile> PatientProfiles => Set<PatientProfile>();
    public DbSet<BloodPressureReading> BloodPressureReadings => Set<BloodPressureReading>();
    public DbSet<SugarReading> SugarReadings => Set<SugarReading>();
    public DbSet<Medication> Medications => Set<Medication>();
    public DbSet<MedicationChange> MedicationChanges => Set<MedicationChange>();
    public DbSet<PrescriptionDispatch> PrescriptionDispatches => Set<PrescriptionDispatch>();
    public DbSet<MedicationSchedule> MedicationSchedules => Set<MedicationSchedule>();
    public DbSet<MedicationAdministration> MedicationAdministrations => Set<MedicationAdministration>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<AppointmentReminder> AppointmentReminders => Set<AppointmentReminder>();
    public DbSet<MedicationReminder> MedicationReminders => Set<MedicationReminder>();
    public DbSet<ToDoReminder> ToDoReminders => Set<ToDoReminder>();
    public DbSet<ApplicationVoiceReminder> ApplicationVoiceReminders => Set<ApplicationVoiceReminder>();
    public DbSet<Doctor> Doctors => Set<Doctor>();
    public DbSet<LabReport> LabReports => Set<LabReport>();
    public DbSet<LabResult> LabResults => Set<LabResult>();
    public DbSet<ToDoItem> ToDoItems => Set<ToDoItem>();
    public DbSet<UserDashboardLayout> UserDashboardLayouts => Set<UserDashboardLayout>();
    public DbSet<ChartAccessRequest> ChartAccessRequests => Set<ChartAccessRequest>();
    public DbSet<ChartAccessGrant> ChartAccessGrants => Set<ChartAccessGrant>();
    public DbSet<ClinicalNote> ClinicalNotes => Set<ClinicalNote>();
    public DbSet<VisitMessage> VisitMessages => Set<VisitMessage>();
    public DbSet<VideoVisitSession> VideoVisitSessions => Set<VideoVisitSession>();
    public DbSet<AfterVisitSummary> AfterVisitSummaries => Set<AfterVisitSummary>();
    public DbSet<MedicalTranscript> MedicalTranscripts => Set<MedicalTranscript>();
    public DbSet<ReferralOrder> ReferralOrders => Set<ReferralOrder>();
    public DbSet<ScheduleSeat> ScheduleSeats => Set<ScheduleSeat>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<PatientProfile>()
            .HasOne(x => x.User)
            .WithOne(u => u.Profile)
            .HasForeignKey<PatientProfile>(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<PatientProfile>().HasIndex(x => x.UserId).IsUnique();
        builder.Entity<PatientProfile>().HasIndex(x => x.MonitorLinkToken).IsUnique();

        builder.Entity<BloodPressureReading>()
            .HasOne(x => x.User)
            .WithMany(u => u.BloodPressureReadings)
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<SugarReading>()
            .HasOne(x => x.User)
            .WithMany(u => u.SugarReadings)
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<Medication>()
            .HasOne(x => x.User)
            .WithMany(u => u.Medications)
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<Appointment>()
            .HasOne(x => x.User)
            .WithMany(u => u.Appointments)
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<MedicationSchedule>()
            .HasOne(x => x.Medication)
            .WithMany(m => m.Schedules)
            .HasForeignKey(x => x.MedicationId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<MedicationSchedule>()
            .HasIndex(x => new { x.MedicationId, x.TimeSlot })
            .IsUnique();

        builder.Entity<MedicationChange>()
            .HasOne(x => x.Medication)
            .WithMany(x => x.Changes)
            .HasForeignKey(x => x.MedicationId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<MedicationChange>().HasIndex(x => new { x.MedicationId, x.ChangedAt });
        builder.Entity<MedicationChange>().HasIndex(x => new { x.PatientUserId, x.ChangedAt });

        builder.Entity<PrescriptionDispatch>()
            .HasOne<Medication>()
            .WithMany()
            .HasForeignKey(x => x.MedicationId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<PrescriptionDispatch>().HasIndex(x => new { x.MedicationId, x.CreatedAt });
        builder.Entity<PrescriptionDispatch>().HasIndex(x => new { x.PatientUserId, x.CreatedAt });

        builder.Entity<MedicationAdministration>()
            .HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<MedicationAdministration>()
            .HasOne(x => x.Medication)
            .WithMany()
            .HasForeignKey(x => x.MedicationId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<MedicationAdministration>()
            .HasIndex(x => new { x.UserId, x.MedicationId, x.ScheduledDate, x.TimeSlot })
            .IsUnique();

        builder.Entity<BloodPressureReading>().HasIndex(x => new { x.UserId, x.RecordedAt });
        builder.Entity<SugarReading>().HasIndex(x => new { x.UserId, x.RecordedAt });
        builder.Entity<Appointment>().HasIndex(x => new { x.UserId, x.StartsAt });

        builder.Entity<AppointmentReminder>()
            .HasOne(x => x.Appointment)
            .WithMany()
            .HasForeignKey(x => x.AppointmentId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<AppointmentReminder>()
            .HasIndex(x => new { x.AppointmentId, x.Kind, x.Channel, x.StartsAtSnapshot })
            .IsUnique();

        builder.Entity<MedicationReminder>()
            .HasIndex(x => new { x.UserId, x.ScheduledDate, x.TimeSlot })
            .IsUnique();

        builder.Entity<ToDoReminder>()
            .HasOne(x => x.ToDoItem)
            .WithMany()
            .HasForeignKey(x => x.ToDoItemId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<ToDoReminder>()
            .HasIndex(x => new { x.ToDoItemId, x.Kind, x.FinishBySnapshot })
            .IsUnique();

        builder.Entity<ApplicationVoiceReminder>()
            .HasIndex(x => new { x.UserId, x.ReminderKey })
            .IsUnique();

        builder.Entity<Doctor>()
            .HasOne(x => x.User)
            .WithMany(u => u.Doctors)
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<Doctor>().HasIndex(x => new { x.UserId, x.Name });

        builder.Entity<LabReport>()
            .HasOne(x => x.User)
            .WithMany(u => u.LabReports)
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<LabResult>()
            .HasOne(x => x.LabReport)
            .WithMany(r => r.Results)
            .HasForeignKey(x => x.LabReportId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<LabReport>().HasIndex(x => new { x.UserId, x.ReportDate });
        builder.Entity<LabResult>().HasIndex(x => new { x.LabReportId, x.TestCode }).IsUnique();

        builder.Entity<ToDoItem>()
            .HasOne(x => x.User)
            .WithMany(u => u.ToDoItems)
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<ToDoItem>().HasIndex(x => new { x.UserId, x.FinishBy });

        builder.Entity<UserDashboardLayout>()
            .HasOne(x => x.User)
            .WithOne(u => u.DashboardLayout)
            .HasForeignKey<UserDashboardLayout>(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<UserDashboardLayout>().HasIndex(x => x.UserId).IsUnique();

        builder.Entity<ChartAccessRequest>()
            .HasOne(x => x.Doctor)
            .WithMany()
            .HasForeignKey(x => x.DoctorUserId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<ChartAccessRequest>()
            .HasOne(x => x.Patient)
            .WithMany()
            .HasForeignKey(x => x.PatientUserId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<ChartAccessRequest>().HasIndex(x => new { x.DoctorUserId, x.Status });
        builder.Entity<ChartAccessRequest>().HasIndex(x => new { x.PatientUserId, x.Status });

        builder.Entity<ChartAccessGrant>()
            .HasOne(x => x.Doctor)
            .WithMany()
            .HasForeignKey(x => x.DoctorUserId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<ChartAccessGrant>()
            .HasOne(x => x.Patient)
            .WithMany()
            .HasForeignKey(x => x.PatientUserId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<ChartAccessGrant>().HasIndex(x => new { x.DoctorUserId, x.PatientUserId }).IsUnique();

        ConfigureVisit<ClinicalNote>(builder);
        builder.Entity<ClinicalNote>().HasIndex(x => new { x.PatientUserId, x.CreatedAt });
        ConfigureVisit<VisitMessage>(builder);
        builder.Entity<VisitMessage>().HasIndex(x => new { x.PatientUserId, x.DoctorUserId, x.SentAt });
        builder.Entity<VideoVisitSession>().ToTable("VideoVisits");
        ConfigureVisit<VideoVisitSession>(builder);
        builder.Entity<VideoVisitSession>().HasIndex(x => new { x.PatientUserId, x.DoctorUserId, x.CreatedAt });
        ConfigureVisit<AfterVisitSummary>(builder);
        builder.Entity<AfterVisitSummary>().HasIndex(x => new { x.PatientUserId, x.CreatedAt });
        builder.Entity<MedicalTranscript>().ToTable("MedicalTranscripts");
        ConfigureVisit<MedicalTranscript>(builder);
        builder.Entity<MedicalTranscript>().HasIndex(x => new { x.PatientUserId, x.DoctorUserId, x.CreatedAt });
        ConfigureVisit<ReferralOrder>(builder);
        builder.Entity<ReferralOrder>().HasIndex(x => new { x.PatientUserId, x.CreatedAt });

        builder.Entity<ScheduleSeat>().HasIndex(x => new { x.DoctorUserId, x.StartsAt }).IsUnique();
        builder.Entity<ScheduleSeat>().HasIndex(x => x.PatientUserId);
        builder.Entity<ScheduleSeat>().HasIndex(x => x.AppointmentId);

        ApplyPhiEncryption(builder);
    }

    private static void ConfigureVisit<T>(ModelBuilder builder)
        where T : class
    {
        builder.Entity<T>().HasOne<ApplicationUser>().WithMany().HasForeignKey("PatientUserId").OnDelete(DeleteBehavior.Cascade);
        builder.Entity<T>().HasOne<ApplicationUser>().WithMany().HasForeignKey("DoctorUserId").OnDelete(DeleteBehavior.Restrict);
    }

    private void ApplyPhiEncryption(ModelBuilder builder)
    {
        var required = PhiValueConverters.RequiredString(_phi);
        var optional = PhiValueConverters.OptionalString(_phi);
        var lookup = PhiValueConverters.RequiredLookup(_phi);
        var optionalLookup = PhiValueConverters.OptionalLookup(_phi);
        var bytes = PhiValueConverters.OptionalBytes(_phi);
        var date = PhiValueConverters.OptionalDate(_phi);
        var whole = PhiValueConverters.RequiredInt(_phi);
        var optionalWhole = PhiValueConverters.OptionalInt(_phi);
        var number = PhiValueConverters.RequiredDecimal(_phi);
        var sugarKind = PhiValueConverters.SugarKindValue(_phi);

        builder.Entity<ApplicationUser>().Property(x => x.FullName)
            .HasConversion(required)
            .HasColumnType("text");
        builder.Entity<ApplicationUser>().Property(x => x.Specialty)
            .HasConversion(optional)
            .HasColumnType("text");
        builder.Entity<ApplicationUser>().Property(x => x.ClinicAddress)
            .HasConversion(optional)
            .HasColumnType("text");
        builder.Entity<ApplicationUser>().Property(x => x.MedicalSchool)
            .HasConversion(optional)
            .HasColumnType("text");
        builder.Entity<ApplicationUser>().Property(x => x.LicenseState)
            .HasConversion(optional)
            .HasColumnType("text");
        builder.Entity<ApplicationUser>().Property(x => x.LicenseNumber)
            .HasConversion(optional)
            .HasColumnType("text");
        builder.Entity<ApplicationUser>().Property(x => x.Npi)
            .HasConversion(optional)
            .HasColumnType("text");
        builder.Entity<ApplicationUser>().Property(x => x.Email)
            .HasMaxLength(2048)
            .HasConversion(optionalLookup)
            .HasColumnType("text");
        builder.Entity<ApplicationUser>().Property(x => x.NormalizedEmail)
            .HasMaxLength(2048)
            .HasConversion(optionalLookup)
            .HasColumnType("text");
        builder.Entity<ApplicationUser>().Property(x => x.UserName)
            .HasMaxLength(2048)
            .HasConversion(optionalLookup)
            .HasColumnType("text");
        builder.Entity<ApplicationUser>().Property(x => x.NormalizedUserName)
            .HasMaxLength(2048)
            .HasConversion(optionalLookup)
            .HasColumnType("text");
        builder.Entity<ApplicationUser>().Property(x => x.PhoneNumber)
            .HasConversion(optional)
            .HasColumnType("text");

        builder.Entity<PatientProfile>().Property(x => x.Sex).HasConversion(optional).HasColumnType("text");
        builder.Entity<PatientProfile>().Property(x => x.Phone).HasConversion(optional).HasColumnType("text");
        builder.Entity<PatientProfile>().Property(x => x.SmsConsentPhone).HasConversion(optional).HasColumnType("text");
        builder.Entity<PatientProfile>().Property(x => x.HomeAddress).HasConversion(optional).HasColumnType("text");
        builder.Entity<PatientProfile>().Property(x => x.NamePronunciation).HasConversion(optional).HasColumnType("text");
        builder.Entity<PatientProfile>().Property(x => x.Notes).HasConversion(optional).HasColumnType("text");
        builder.Entity<PatientProfile>().Property(x => x.FamilyContactName).HasConversion(optional).HasColumnType("text");
        builder.Entity<PatientProfile>().Property(x => x.FamilyContactPhone).HasConversion(optional).HasColumnType("text");
        builder.Entity<PatientProfile>().Property(x => x.MonitorAccessCode).HasConversion(optional).HasColumnType("text");
        builder.Entity<PatientProfile>().Property(x => x.DateOfBirth).HasConversion(date).HasColumnType("text");
        builder.Entity<PatientProfile>().Property(x => x.ProfilePhotoData).HasConversion(bytes);
        builder.Entity<PatientProfile>().Property(x => x.FamilyContactPhotoData).HasConversion(bytes);

        builder.Entity<BloodPressureReading>().Property(x => x.Systolic).HasConversion(whole).HasColumnType("text");
        builder.Entity<BloodPressureReading>().Property(x => x.Diastolic).HasConversion(whole).HasColumnType("text");
        builder.Entity<BloodPressureReading>().Property(x => x.Pulse).HasConversion(optionalWhole).HasColumnType("text");
        builder.Entity<BloodPressureReading>().Property(x => x.Notes).HasConversion(optional).HasColumnType("text");
        builder.Entity<SugarReading>().Property(x => x.Value).HasConversion(number).HasColumnType("text");
        builder.Entity<SugarReading>().Property(x => x.Unit).HasConversion(required).HasColumnType("text");
        builder.Entity<SugarReading>().Property(x => x.Kind).HasConversion(sugarKind).HasColumnType("text");
        builder.Entity<SugarReading>().Property(x => x.Notes).HasConversion(optional).HasColumnType("text");

        builder.Entity<Medication>().Property(x => x.Name).HasConversion(required).HasColumnType("text");
        builder.Entity<Medication>().Property(x => x.Dosage).HasConversion(required).HasColumnType("text");
        builder.Entity<Medication>().Property(x => x.Frequency).HasConversion(required).HasColumnType("text");
        builder.Entity<Medication>().Property(x => x.Purpose).HasConversion(optional).HasColumnType("text");
        builder.Entity<Medication>().Property(x => x.Notes).HasConversion(optional).HasColumnType("text");
        builder.Entity<Medication>().Property(x => x.PrescribedBy).HasConversion(required).HasColumnType("text");
        builder.Entity<MedicationChange>().Property(x => x.ActorName).HasConversion(required).HasColumnType("text");
        builder.Entity<MedicationChange>().Property(x => x.Summary).HasConversion(required).HasColumnType("text");
        builder.Entity<PrescriptionDispatch>().Property(x => x.Destination).HasConversion(required).HasColumnType("text");
        builder.Entity<PrescriptionDispatch>().Property(x => x.Detail).HasConversion(required).HasColumnType("text");

        builder.Entity<Appointment>().Property(x => x.Title).HasConversion(required).HasColumnType("text");
        builder.Entity<Appointment>().Property(x => x.ProviderName).HasConversion(required).HasColumnType("text");
        builder.Entity<Appointment>().Property(x => x.Location).HasConversion(required).HasColumnType("text");
        builder.Entity<Appointment>().Property(x => x.Purpose).HasConversion(optional).HasColumnType("text");
        builder.Entity<Appointment>().Property(x => x.Notes).HasConversion(optional).HasColumnType("text");

        builder.Entity<Doctor>().Property(x => x.Name).HasConversion(required).HasColumnType("text");
        builder.Entity<Doctor>().Property(x => x.Specialty).HasConversion(required).HasColumnType("text");
        builder.Entity<Doctor>().Property(x => x.PhoneNumber).HasConversion(required).HasColumnType("text");

        builder.Entity<LabReport>().Property(x => x.Notes).HasConversion(optional).HasColumnType("text");
        builder.Entity<LabReport>().Property(x => x.Status).HasConversion(optional).HasColumnType("text");
        builder.Entity<LabReport>().Property(x => x.OrderingDoctorName).HasConversion(optional).HasColumnType("text");
        builder.Entity<LabReport>().Property(x => x.OrderedTestCodes).HasConversion(optional).HasColumnType("text");
        builder.Entity<ClinicalNote>().Property(x => x.AuthorName).HasConversion(required).HasColumnType("text");
        builder.Entity<ClinicalNote>().Property(x => x.Body).HasConversion(required).HasColumnType("text");
        builder.Entity<VisitMessage>().Property(x => x.Body).HasConversion(required).HasColumnType("text");
        builder.Entity<VideoVisitSession>().Property(x => x.DoctorName).HasConversion(required).HasColumnType("text");
        builder.Entity<VideoVisitSession>().Property(x => x.Specialty).HasConversion(optional).HasColumnType("text");
        builder.Entity<AfterVisitSummary>().Property(x => x.AuthorName).HasConversion(required).HasColumnType("text");
        builder.Entity<AfterVisitSummary>().Property(x => x.Body).HasConversion(required).HasColumnType("text");
        builder.Entity<MedicalTranscript>().Property(x => x.DoctorName).HasConversion(required).HasColumnType("text");
        builder.Entity<MedicalTranscript>().Property(x => x.Body).HasConversion(required).HasColumnType("text");
        builder.Entity<ReferralOrder>().Property(x => x.AuthorName).HasConversion(required).HasColumnType("text");
        builder.Entity<ReferralOrder>().Property(x => x.Specialty).HasConversion(required).HasColumnType("text");
        builder.Entity<ReferralOrder>().Property(x => x.ClinicianName).HasConversion(optional).HasColumnType("text");
        builder.Entity<ReferralOrder>().Property(x => x.Reason).HasConversion(required).HasColumnType("text");
        builder.Entity<LabResult>().Property(x => x.TestCode).HasConversion(lookup).HasColumnType("text");
        builder.Entity<LabResult>().Property(x => x.Value).HasConversion(number).HasColumnType("text");
        builder.Entity<LabResult>().Property(x => x.Unit).HasConversion(optional).HasColumnType("text");
        builder.Entity<ChartAccessRequest>().Property(x => x.RequestedName).HasConversion(required).HasColumnType("text");
        builder.Entity<ChartAccessRequest>().Property(x => x.RequestedDateOfBirth).HasConversion(date).HasColumnType("text");
        builder.Entity<ToDoItem>().Property(x => x.Description).HasConversion(required).HasColumnType("text");
        builder.Entity<ToDoItem>().Property(x => x.Notes).HasConversion(optional).HasColumnType("text");
        builder.Entity<MedicationAdministration>().Property(x => x.RecordedByName)
            .HasConversion(optional)
            .HasColumnType("text");
        builder.Entity<AppointmentReminder>().Property(x => x.Detail)
            .HasConversion(optional)
            .HasColumnType("text");
        builder.Entity<ScheduleSeat>().Property(x => x.Purpose)
            .HasConversion(optional)
            .HasColumnType("text");
    }
}
