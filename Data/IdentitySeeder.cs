using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MedicalManager.Data.Security;

namespace MedicalManager.Data;

public static class IdentitySeeder
{
    public const string DemoPatientEmail = "patient@medicalmanager.local";
    public const string DemoPatientPassword = "Patient123!";
    public const string DemoDoctorEmail = "doctor@medicalmanager.local";
    public const string DemoDoctorPassword = "Doctor123!";

    public static async Task SeedAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        try
        {
            await db.Database.ExecuteSqlRawAsync("DELETE FROM \"__EFMigrationsLock\"");
        }
        catch (Exception)
        {
            // Lock table may not exist yet on first run.
        }

        if (db.Database.IsSqlite())
        {
            await db.Database.MigrateAsync();
            await EnsureProfilePhotoColumnsAsync(db);
            await EnsureMedicationPurposeColumnAsync(db);
            await EnsureOnboardingColumnsAsync(db);
        }
        else
        {
            await db.Database.EnsureCreatedAsync();
        }

        await EnsureOnboardingColumnsAsync(db);
        await EnsureFamilyContactColumnsAsync(db);
        await EnsurePolicyAcceptanceColumnsAsync(db);
        await EnsureSmsConsentColumnsAsync(db);
        await EnsureDoctorCredentialColumnsAsync(db);
        await EnsureChartAccessSchemaAsync(db);
        await EnsureVirtualVisitSchemaAsync(db);
        await EnsureMedicationHistorySchemaAsync(db);
        await EnsurePrescriptionDispatchSchemaAsync(db);
        await EnsureMonitorColumnsAsync(db);
        await EnsureAppointmentReminderSchemaAsync(db);
        await EnsureCareReminderSchemaAsync(db);
        await EnsureApplicationVoiceSchemaAsync(db);

        var protector = scope.ServiceProvider.GetRequiredService<IPhiProtector>();
        try
        {
            var encryptedFields = await PhiAtRestMigrator.ApplyAsync(db, protector);
            if (encryptedFields > 0)
            {
                var phiLog = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("PhiAtRest");
                phiLog.LogInformation("Encrypted {Count} stored values that were still plaintext.", encryptedFields);
            }
        }
        catch (Exception ex)
        {
            var phiLog = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("PhiAtRest");
            phiLog.LogError(ex, "Stored PHI encryption did not finish. The app will keep running.");
        }

        try
        {
            await EnsureDashboardLayoutsTableAsync(db);
        }
        catch (Exception)
        {
            // Table may already exist from EnsureCreated or a prior migration.
        }

        try
        {
            await EnsureToDoItemsTableAsync(db);
        }
        catch (Exception)
        {
            // Table may already exist from EnsureCreated or a prior migration.
        }

        try
        {
            await EnsureScheduleSeatsTableAsync(db);
        }
        catch (Exception)
        {
            // Table may already exist from EnsureCreated or a prior migration.
        }

        try
        {
            await EnsureOnboardingColumnsAsync(db);
        }
        catch (Exception)
        {
            // Columns may already exist from EnsureCreated or a prior migration.
        }

        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var role in AppRoles.All)
        {
            if (!await roles.RoleExistsAsync(role))
            {
                await roles.CreateAsync(new IdentityRole(role));
            }
        }

        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var patient = await EnsureUserAsync(users, DemoPatientEmail, DemoPatientPassword, "Alex Rivera", AppRoles.Patient);
        var doctor = await EnsureUserAsync(users, DemoDoctorEmail, DemoDoctorPassword, "Dr. Morgan Chen", AppRoles.Doctor);
        if (db.Database.IsSqlite())
            await EnsureDemoVisitGrantAsync(db, doctor.Id, patient.Id);

        if (!await db.PatientProfiles.AnyAsync(x => x.UserId == patient.Id))
        {
            db.PatientProfiles.Add(new PatientProfile
            {
                UserId = patient.Id,
                DateOfBirth = new DateOnly(1988, 4, 12),
                Sex = "Female",
                Phone = "555-0142",
                HomeAddress = "100 Congress Ave, Austin, TX 78701",
                Notes = "Demo patient monitoring blood pressure and glucose.",
                HasCompletedOnboarding = true,
                OnboardingCompletedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }
        else
        {
            var demoProfile = await db.PatientProfiles.FirstOrDefaultAsync(x => x.UserId == patient.Id);
            if (demoProfile is not null && !demoProfile.HasCompletedOnboarding)
            {
                demoProfile.HasCompletedOnboarding = true;
                demoProfile.OnboardingCompletedAt ??= DateTime.UtcNow;
                await db.SaveChangesAsync();
            }

            if (demoProfile is not null && string.IsNullOrWhiteSpace(demoProfile.HomeAddress))
            {
                demoProfile.HomeAddress = "100 Congress Ave, Austin, TX 78701";
                demoProfile.DateOfBirth ??= new DateOnly(1988, 4, 12);
                await db.SaveChangesAsync();
            }
        }

        await EnsurePatientProfilesAsync(db, users);
        await EnsureDemoMedicationPurposesAsync(db, patient.Id);

        if (!await db.BloodPressureReadings.AnyAsync(x => x.UserId == patient.Id))
        {
            var today = DateTime.Today;
            db.BloodPressureReadings.AddRange(
                new BloodPressureReading { UserId = patient.Id, Systolic = 118, Diastolic = 76, Pulse = 68, RecordedAt = today.AddDays(-9).AddHours(8), Notes = "Morning reading" },
                new BloodPressureReading { UserId = patient.Id, Systolic = 122, Diastolic = 78, Pulse = 70, RecordedAt = today.AddDays(-8).AddHours(8) },
                new BloodPressureReading { UserId = patient.Id, Systolic = 128, Diastolic = 82, Pulse = 72, RecordedAt = today.AddDays(-7).AddHours(8) },
                new BloodPressureReading { UserId = patient.Id, Systolic = 134, Diastolic = 86, Pulse = 74, RecordedAt = today.AddDays(-6).AddHours(8), Notes = "After a salty dinner" },
                new BloodPressureReading { UserId = patient.Id, Systolic = 126, Diastolic = 80, Pulse = 69, RecordedAt = today.AddDays(-5).AddHours(8) },
                new BloodPressureReading { UserId = patient.Id, Systolic = 142, Diastolic = 91, Pulse = 78, RecordedAt = today.AddDays(-4).AddHours(19), Notes = "Evening spike" },
                new BloodPressureReading { UserId = patient.Id, Systolic = 130, Diastolic = 84, Pulse = 71, RecordedAt = today.AddDays(-3).AddHours(8) },
                new BloodPressureReading { UserId = patient.Id, Systolic = 121, Diastolic = 77, Pulse = 66, RecordedAt = today.AddDays(-2).AddHours(8) },
                new BloodPressureReading { UserId = patient.Id, Systolic = 119, Diastolic = 75, Pulse = 67, RecordedAt = today.AddDays(-1).AddHours(8) },
                new BloodPressureReading { UserId = patient.Id, Systolic = 124, Diastolic = 79, Pulse = 68, RecordedAt = today.AddHours(8) });

            db.SugarReadings.AddRange(
                new SugarReading { UserId = patient.Id, Value = 92, Kind = SugarKind.Fasting, RecordedAt = today.AddDays(-9).AddHours(7) },
                new SugarReading { UserId = patient.Id, Value = 138, Kind = SugarKind.AfterMeal, RecordedAt = today.AddDays(-9).AddHours(13) },
                new SugarReading { UserId = patient.Id, Value = 98, Kind = SugarKind.Fasting, RecordedAt = today.AddDays(-7).AddHours(7) },
                new SugarReading { UserId = patient.Id, Value = 162, Kind = SugarKind.AfterMeal, RecordedAt = today.AddDays(-6).AddHours(13), Notes = "Pasta lunch" },
                new SugarReading { UserId = patient.Id, Value = 104, Kind = SugarKind.Fasting, RecordedAt = today.AddDays(-5).AddHours(7) },
                new SugarReading { UserId = patient.Id, Value = 118, Kind = SugarKind.Random, RecordedAt = today.AddDays(-4).AddHours(16) },
                new SugarReading { UserId = patient.Id, Value = 89, Kind = SugarKind.Fasting, RecordedAt = today.AddDays(-3).AddHours(7) },
                new SugarReading { UserId = patient.Id, Value = 146, Kind = SugarKind.AfterMeal, RecordedAt = today.AddDays(-2).AddHours(13) },
                new SugarReading { UserId = patient.Id, Value = 95, Kind = SugarKind.Fasting, RecordedAt = today.AddDays(-1).AddHours(7) },
                new SugarReading { UserId = patient.Id, Value = 132, Kind = SugarKind.AfterMeal, RecordedAt = today.AddHours(13) });

            var lisinopril = new Medication
            {
                UserId = patient.Id,
                Name = "Lisinopril",
                Dosage = "10 mg",
                Frequency = "Once daily",
                Purpose = "Blood pressure",
                PrescribedBy = "Dr. Morgan Chen",
                Notes = "Take in the morning with water.",
                IsActive = true,
                StartDate = DateOnly.FromDateTime(today.AddMonths(-6))
            };
            var metformin = new Medication
            {
                UserId = patient.Id,
                Name = "Metformin",
                Dosage = "500 mg",
                Frequency = "Twice daily",
                Purpose = "Blood sugar",
                PrescribedBy = "Dr. Morgan Chen",
                Notes = "Take with breakfast and dinner.",
                IsActive = true,
                StartDate = DateOnly.FromDateTime(today.AddMonths(-4))
            };
            var atorvastatin = new Medication
            {
                UserId = patient.Id,
                Name = "Atorvastatin",
                Dosage = "20 mg",
                Frequency = "Once daily at bedtime",
                Purpose = "Cholesterol",
                PrescribedBy = "Dr. Sarah Kim",
                Notes = "Cholesterol support.",
                IsActive = true,
                StartDate = DateOnly.FromDateTime(today.AddMonths(-2))
            };
            db.Medications.AddRange(
                lisinopril,
                metformin,
                atorvastatin,
                new Medication
                {
                    UserId = patient.Id,
                    Name = "Ibuprofen",
                    Dosage = "200 mg",
                    Frequency = "As needed",
                    Notes = "Stopped after knee pain resolved.",
                    IsActive = false,
                    StartDate = DateOnly.FromDateTime(today.AddMonths(-1)),
                    EndDate = DateOnly.FromDateTime(today.AddDays(-10))
                });

            await db.SaveChangesAsync();

            db.MedicationSchedules.AddRange(
                new MedicationSchedule { MedicationId = lisinopril.Id, TimeSlot = MedicationTimeSlot.Morning },
                new MedicationSchedule { MedicationId = metformin.Id, TimeSlot = MedicationTimeSlot.Morning },
                new MedicationSchedule { MedicationId = metformin.Id, TimeSlot = MedicationTimeSlot.Evening },
                new MedicationSchedule { MedicationId = atorvastatin.Id, TimeSlot = MedicationTimeSlot.Bedtime });

            db.Appointments.AddRange(
                new Appointment
                {
                    UserId = patient.Id,
                    Title = "Annual physical",
                    ProviderName = "Dr. Morgan Chen",
                    Location = "Main Clinic, Room 214",
                    StartsAt = today.AddDays(-21).AddHours(9),
                    EndsAt = today.AddDays(-21).AddHours(9).AddMinutes(45),
                    Status = AppointmentStatus.Completed,
                    Notes = "Discussed BP home log."
                },
                new Appointment
                {
                    UserId = patient.Id,
                    Title = "Nutrition consult",
                    ProviderName = "Riley Patel, RD",
                    Location = "Wellness Center",
                    StartsAt = today.AddDays(-8).AddHours(14),
                    EndsAt = today.AddDays(-8).AddHours(15),
                    Status = AppointmentStatus.Cancelled,
                    Notes = "Rescheduled by patient."
                },
                new Appointment
                {
                    UserId = patient.Id,
                    Title = "Cardiology follow-up",
                    ProviderName = "Dr. Morgan Chen",
                    Location = "Main Clinic, Room 214",
                    StartsAt = DemoPastVisitStart(today),
                    EndsAt = DemoPastVisitStart(today).AddMinutes(30),
                    Status = AppointmentStatus.Scheduled,
                    Notes = "Left Scheduled so dashboard auto-miss can demonstrate Missed."
                },
                new Appointment
                {
                    UserId = patient.Id,
                    Title = "Blood pressure check",
                    ProviderName = "Dr. Morgan Chen",
                    Location = "Main Clinic, Room 214",
                    StartsAt = today.AddHours(14),
                    EndsAt = today.AddHours(14).AddMinutes(30),
                    Status = AppointmentStatus.Scheduled,
                    Notes = "Review home BP log."
                },
                new Appointment
                {
                    UserId = patient.Id,
                    Title = "Follow-up visit",
                    ProviderName = "Dr. Morgan Chen",
                    Location = "Main Clinic, Room 214",
                    StartsAt = today.AddDays(3).AddHours(10),
                    EndsAt = today.AddDays(3).AddHours(10).AddMinutes(30),
                    Status = AppointmentStatus.Scheduled
                },
                new Appointment
                {
                    UserId = patient.Id,
                    Title = "Lab work",
                    ProviderName = "Community Lab",
                    Location = "West Wing, Lab 2",
                    StartsAt = today.AddDays(10).AddHours(8),
                    EndsAt = today.AddDays(10).AddHours(8).AddMinutes(20),
                    Status = AppointmentStatus.Scheduled,
                    Notes = "Fasting glucose and lipid panel."
                });
            await db.SaveChangesAsync();
        }

        await EnsureDemoMedicationSchedulesAsync(db, patient.Id);
        await EnsureDemoLabReportsAsync(db, patient.Id);
        await EnsureDemoPastScheduledAppointmentAsync(db, patient.Id);
        await EnsureDemoToDosAsync(db, patient.Id);
        await db.SaveChangesAsync();
    }

    internal const string DemoPastScheduledTitle = "Cardiology follow-up";

    private static DateTime DemoPastVisitStart(DateTime today)
    {
        var now = DateTime.Now;
        if (today.Day >= 3)
            return today.AddDays(-2).AddHours(11);
        if (now.TimeOfDay >= TimeSpan.FromHours(10))
            return today.AddHours(9);
        return now.AddHours(-2);
    }

    private static async Task EnsureDemoPastScheduledAppointmentAsync(ApplicationDbContext db, string patientId)
    {
        var titles = await db.Appointments
            .Where(x => x.UserId == patientId)
            .Select(x => x.Title)
            .ToListAsync();
        if (titles.Contains(DemoPastScheduledTitle, StringComparer.Ordinal))
            return;

        var start = DemoPastVisitStart(DateTime.Today);
        db.Appointments.Add(new Appointment
        {
            UserId = patientId,
            Title = DemoPastScheduledTitle,
            ProviderName = "Dr. Morgan Chen",
            Location = "Main Clinic, Room 214",
            StartsAt = start,
            EndsAt = start.AddMinutes(30),
            Status = AppointmentStatus.Scheduled,
            Notes = "Left Scheduled so dashboard auto-miss can demonstrate Missed."
        });
    }

    private static async Task EnsureDemoToDosAsync(ApplicationDbContext db, string patientId)
    {
        var today = DateTime.Today;
        var existing = await db.ToDoItems
            .Where(x => x.UserId == patientId)
            .Select(x => x.Description)
            .ToListAsync();
        var known = existing.ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var item in DemoToDos(patientId, today))
        {
            if (known.Contains(item.Description)) continue;
            db.ToDoItems.Add(item);
        }
    }

    private static IEnumerable<ToDoItem> DemoToDos(string patientId, DateTime today)
    {
        yield return new ToDoItem
        {
            UserId = patientId,
            Description = "Refill Lisinopril",
            FinishBy = today.AddDays(1).AddHours(17),
            Priority = ToDoPriority.High,
            Notes = "Pharmacy closes at 6pm."
        };
        yield return new ToDoItem
        {
            UserId = patientId,
            Description = "Call clinic about missed cardiology visit",
            FinishBy = today.AddDays(-1).AddHours(12),
            Priority = ToDoPriority.High,
            Notes = "Reschedule the follow-up that showed as missed."
        };
        yield return new ToDoItem
        {
            UserId = patientId,
            Description = "Confirm fasting instructions",
            FinishBy = today.AddHours(18),
            Priority = ToDoPriority.High,
            Notes = "Water is fine; skip breakfast."
        };
        yield return new ToDoItem
        {
            UserId = patientId,
            Description = "Schedule pharmacy delivery",
            FinishBy = today.AddDays(2).AddHours(11),
            Priority = ToDoPriority.High,
            Notes = "Ask about weekend hours."
        };
        yield return new ToDoItem
        {
            UserId = patientId,
            Description = "Fast before lab work",
            FinishBy = today.AddDays(10).AddHours(7),
            Priority = ToDoPriority.Medium,
            Notes = "Nothing to eat after midnight."
        };
        yield return new ToDoItem
        {
            UserId = patientId,
            Description = "Bring home BP log to appointment",
            FinishBy = today.AddDays(3).AddHours(9),
            Priority = ToDoPriority.Medium,
            Notes = "Last 7 days of morning readings."
        };
        yield return new ToDoItem
        {
            UserId = patientId,
            Description = "Pack insurance card",
            FinishBy = today.AddDays(6).AddHours(8),
            Priority = ToDoPriority.Medium,
            Notes = "Keep it with the medication list."
        };
        yield return new ToDoItem
        {
            UserId = patientId,
            Description = "Review nutrition notes",
            FinishBy = today.AddDays(5).AddHours(18),
            Priority = ToDoPriority.Low,
            Notes = "Focus on lower-sodium dinners."
        };
        yield return new ToDoItem
        {
            UserId = patientId,
            Description = "Update emergency contact",
            FinishBy = today.AddDays(8).AddHours(16),
            Priority = ToDoPriority.Low,
            Notes = "Clinic portal profile."
        };
        yield return new ToDoItem
        {
            UserId = patientId,
            Description = "Download visit summary",
            FinishBy = today.AddDays(12).AddHours(14),
            Priority = ToDoPriority.Medium,
            Notes = "Save the last cardiology note."
        };
        yield return new ToDoItem
        {
            UserId = patientId,
            Description = "Pick up glucose test strips",
            FinishBy = today.AddDays(-4).AddHours(16),
            Priority = ToDoPriority.Low,
            IsDone = true,
            Notes = "Completed last week."
        };
    }

    private static async Task EnsureDemoLabReportsAsync(ApplicationDbContext db, string patientId)
    {
        if (await db.LabReports.AnyAsync(x => x.UserId == patientId)) return;

        var today = DateTime.Today;
        var sep2 = new LabReport
        {
            UserId = patientId,
            ReportDate = new DateOnly(today.Year, today.Month, 2),
            Notes = "Fasting lipid panel and CMP",
            CreatedAt = today.AddDays(-8).ToUniversalTime()
        };
        var sep10 = new LabReport
        {
            UserId = patientId,
            ReportDate = DateOnly.FromDateTime(today),
            Notes = "Follow-up glucose and A1c",
            CreatedAt = today.ToUniversalTime()
        };
        var aug15 = new LabReport
        {
            UserId = patientId,
            ReportDate = new DateOnly(today.Year, today.Month, 1).AddMonths(-1).AddDays(14),
            Notes = "Annual wellness labs",
            CreatedAt = today.AddMonths(-1).AddDays(-5).ToUniversalTime()
        };
        var jul20 = new LabReport
        {
            UserId = patientId,
            ReportDate = new DateOnly(today.Year, today.Month, 1).AddMonths(-2).AddDays(19),
            Notes = "Pre-visit baseline",
            CreatedAt = today.AddMonths(-2).ToUniversalTime()
        };

        db.LabReports.AddRange(sep2, sep10, aug15, jul20);
        await db.SaveChangesAsync();

        db.LabResults.AddRange(
            Result(sep2.Id, "glucose", 94),
            Result(sep2.Id, "hba1c", 5.4m),
            Result(sep2.Id, "total-cholesterol", 198),
            Result(sep2.Id, "ldl", 118),
            Result(sep2.Id, "hdl", 52),
            Result(sep2.Id, "triglycerides", 142),
            Result(sep2.Id, "creatinine", 0.9m),
            Result(sep2.Id, "bun", 14),
            Result(sep2.Id, "sodium", 140),
            Result(sep2.Id, "potassium", 4.1m),
            Result(sep2.Id, "hemoglobin", 13.6m),
            Result(sep2.Id, "wbc", 6.8m),
            Result(sep2.Id, "platelets", 245),
            Result(sep2.Id, "tsh", 2.1m),
            Result(sep2.Id, "alt", 22),
            Result(sep2.Id, "ast", 19),

            Result(sep10.Id, "glucose", 118),
            Result(sep10.Id, "hba1c", 6.1m),
            Result(sep10.Id, "ldl", 132),
            Result(sep10.Id, "hdl", 38),
            Result(sep10.Id, "triglycerides", 188),
            Result(sep10.Id, "creatinine", 1.0m),
            Result(sep10.Id, "alt", 62),

            Result(aug15.Id, "glucose", 88),
            Result(aug15.Id, "hba1c", 5.2m),
            Result(aug15.Id, "total-cholesterol", 210),
            Result(aug15.Id, "ldl", 128),
            Result(aug15.Id, "hdl", 48),
            Result(aug15.Id, "triglycerides", 165),
            Result(aug15.Id, "sodium", 138),
            Result(aug15.Id, "potassium", 5.3m),
            Result(aug15.Id, "hemoglobin", 11.8m),
            Result(aug15.Id, "wbc", 11.6m),
            Result(aug15.Id, "tsh", 4.6m),

            Result(jul20.Id, "glucose", 102),
            Result(jul20.Id, "total-cholesterol", 192),
            Result(jul20.Id, "ldl", 96),
            Result(jul20.Id, "hdl", 55),
            Result(jul20.Id, "creatinine", 0.8m),
            Result(jul20.Id, "bun", 18),
            Result(jul20.Id, "hemoglobin", 14.1m),
            Result(jul20.Id, "platelets", 148),
            Result(jul20.Id, "ast", 44));
    }

    private static LabResult Result(int reportId, string code, decimal value)
    {
        var def = LabTestDefinitions.Get(code);
        return new LabResult
        {
            LabReportId = reportId,
            TestCode = code,
            Value = value,
            Unit = def?.Unit
        };
    }

    private static async Task EnsureDemoMedicationSchedulesAsync(ApplicationDbContext db, string patientId)
    {
        if (await db.MedicationSchedules.AnyAsync() || db.MedicationSchedules.Local.Any())
            return;

        var meds = await db.Medications
            .Where(x => x.UserId == patientId && x.IsActive)
            .ToListAsync();

        foreach (var med in meds)
        {
            var slots = med.Name switch
            {
                "Lisinopril" => new[] { MedicationTimeSlot.Morning },
                "Metformin" => new[] { MedicationTimeSlot.Morning, MedicationTimeSlot.Evening },
                "Atorvastatin" => new[] { MedicationTimeSlot.Bedtime },
                _ => Array.Empty<MedicationTimeSlot>()
            };

            foreach (var slot in slots)
            {
                db.MedicationSchedules.Add(new MedicationSchedule
                {
                    MedicationId = med.Id,
                    TimeSlot = slot
                });
            }
        }

        var today = DateTime.Today;
        if (!await db.Appointments.AnyAsync(x => x.UserId == patientId && x.StartsAt.Date == today))
        {
            db.Appointments.Add(new Appointment
            {
                UserId = patientId,
                Title = "Blood pressure check",
                ProviderName = "Dr. Morgan Chen",
                Location = "Main Clinic, Room 214",
                StartsAt = today.AddHours(14),
                EndsAt = today.AddHours(14).AddMinutes(30),
                Status = AppointmentStatus.Scheduled,
                Notes = "Review home BP log."
            });
        }
    }

    private static async Task EnsurePatientProfilesAsync(
        ApplicationDbContext db,
        UserManager<ApplicationUser> users)
    {
        var patients = await users.GetUsersInRoleAsync(AppRoles.Patient);
        foreach (var patient in patients)
        {
            if (await db.PatientProfiles.AnyAsync(p => p.UserId == patient.Id))
                continue;

            db.PatientProfiles.Add(new PatientProfile { UserId = patient.Id });
        }

        await db.SaveChangesAsync();
    }

    private static async Task<ApplicationUser> EnsureUserAsync(
        UserManager<ApplicationUser> users,
        string email,
        string password,
        string fullName,
        string role)
    {
        var user = await users.FindByEmailAsync(email);
        if (user is null)
        {
            user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                FullName = fullName
            };
            var result = await users.CreateAsync(user, password);
            if (!result.Succeeded)
            {
                throw new InvalidOperationException(string.Join("; ", result.Errors.Select(e => e.Description)));
            }
        }

        if (!await users.IsInRoleAsync(user, role))
        {
            await users.AddToRoleAsync(user, role);
        }

        return user;
    }

    private static async Task EnsureMedicationPurposeColumnAsync(ApplicationDbContext db)
    {
        var connection = db.Database.GetDbConnection();
        var wasOpen = connection.State == System.Data.ConnectionState.Open;
        if (!wasOpen)
            await connection.OpenAsync();

        try
        {
            var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = "SELECT name FROM pragma_table_info('Medications')";
                await using var reader = await cmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                    columns.Add(reader.GetString(0));
            }

            await TryAddColumnAsync(db, columns, "Purpose",
                """ALTER TABLE "Medications" ADD COLUMN "Purpose" TEXT NULL""");
        }
        finally
        {
            if (!wasOpen)
                await connection.CloseAsync();
        }
    }

    private static async Task EnsureDemoMedicationPurposesAsync(ApplicationDbContext db, string patientId)
    {
        var purposes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Lisinopril"] = "Blood pressure",
            ["Metformin"] = "Blood sugar",
            ["Atorvastatin"] = "Cholesterol"
        };

        var names = purposes.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var meds = (await db.Medications
                .Where(x => x.UserId == patientId)
                .ToListAsync())
            .Where(x => names.Contains(x.Name))
            .ToList();

        var changed = false;
        foreach (var med in meds)
        {
            if (!string.IsNullOrWhiteSpace(med.Purpose)) continue;
            if (!purposes.TryGetValue(med.Name, out var purpose)) continue;
            med.Purpose = purpose;
            changed = true;
        }

        if (changed)
            await db.SaveChangesAsync();

        var extras = new (string Name, string Dosage, string Frequency, string Purpose, string PrescribedBy, string Notes, DateOnly StartDate)[]
        {
            ("Amlodipine", "5 mg", "Once daily", "Blood pressure", "Dr. Morgan Chen", "Calcium channel blocker.", DateOnly.FromDateTime(DateTime.Today.AddMonths(-5))),
            ("Levothyroxine", "75 mcg", "Once daily", "Thyroid", "Dr. Sarah Kim", "Take on an empty stomach.", DateOnly.FromDateTime(DateTime.Today.AddMonths(-8))),
            ("Omeprazole", "20 mg", "Once daily", "Acid reflux", "Dr. Morgan Chen", "Take before breakfast.", DateOnly.FromDateTime(DateTime.Today.AddMonths(-3)))
        };

        var existingNames = await db.Medications
            .Where(x => x.UserId == patientId)
            .Select(x => x.Name)
            .ToListAsync();
        var existingSet = existingNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = false;
        foreach (var extra in extras)
        {
            if (existingSet.Contains(extra.Name)) continue;
            db.Medications.Add(new Medication
            {
                UserId = patientId,
                Name = extra.Name,
                Dosage = extra.Dosage,
                Frequency = extra.Frequency,
                Purpose = extra.Purpose,
                PrescribedBy = extra.PrescribedBy,
                Notes = extra.Notes,
                IsActive = true,
                StartDate = extra.StartDate
            });
            added = true;
        }

        if (added)
            await db.SaveChangesAsync();
    }

    private static async Task EnsureAppointmentReminderSchemaAsync(ApplicationDbContext db)
    {
        if (db.Database.IsSqlite())
        {
            var connection = db.Database.GetDbConnection();
            var wasOpen = connection.State == System.Data.ConnectionState.Open;
            if (!wasOpen)
                await connection.OpenAsync();

            try
            {
                var profileColumns = await ReadSqliteColumnsAsync(connection, "PatientProfiles");
                await TryAddColumnAsync(db, profileColumns, "HomeAddress",
                    """ALTER TABLE "PatientProfiles" ADD COLUMN "HomeAddress" TEXT NULL""");
                await TryAddColumnAsync(db, profileColumns, "NamePronunciation",
                    """ALTER TABLE "PatientProfiles" ADD COLUMN "NamePronunciation" TEXT NULL""");
                await TryAddColumnAsync(db, profileColumns, "AppointmentRemindersEnabled",
                    """ALTER TABLE "PatientProfiles" ADD COLUMN "AppointmentRemindersEnabled" INTEGER NOT NULL DEFAULT 1""");

                var appointmentColumns = await ReadSqliteColumnsAsync(connection, "Appointments");
                await TryAddColumnAsync(db, appointmentColumns, "Purpose",
                    """ALTER TABLE "Appointments" ADD COLUMN "Purpose" TEXT NULL""");

                await db.Database.ExecuteSqlRawAsync(
                    """
                    CREATE TABLE IF NOT EXISTS "AppointmentReminders" (
                        "Id" INTEGER NOT NULL CONSTRAINT "PK_AppointmentReminders" PRIMARY KEY AUTOINCREMENT,
                        "AppointmentId" INTEGER NOT NULL,
                        "Kind" INTEGER NOT NULL,
                        "Channel" INTEGER NOT NULL,
                        "StartsAtSnapshot" TEXT NOT NULL,
                        "Status" INTEGER NOT NULL,
                        "AttemptCount" INTEGER NOT NULL,
                        "LastAttemptAt" TEXT NULL,
                        "SentAt" TEXT NULL,
                        "ProviderMessageId" TEXT NULL,
                        "Detail" TEXT NULL,
                        CONSTRAINT "FK_AppointmentReminders_Appointments_AppointmentId" FOREIGN KEY ("AppointmentId") REFERENCES "Appointments" ("Id") ON DELETE CASCADE
                    );
                    """);
                await db.Database.ExecuteSqlRawAsync(
                    """
                    CREATE UNIQUE INDEX IF NOT EXISTS "IX_AppointmentReminders_AppointmentId_Kind_Channel_StartsAtSnapshot"
                    ON "AppointmentReminders" ("AppointmentId", "Kind", "Channel", "StartsAtSnapshot");
                    """);
            }
            finally
            {
                if (!wasOpen)
                    await connection.CloseAsync();
            }

            return;
        }

        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "PatientProfiles" ADD COLUMN IF NOT EXISTS "HomeAddress" text NULL;""");
        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "PatientProfiles" ADD COLUMN IF NOT EXISTS "NamePronunciation" text NULL;""");
        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "PatientProfiles" ADD COLUMN IF NOT EXISTS "AppointmentRemindersEnabled" boolean NOT NULL DEFAULT TRUE;""");
        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "Appointments" ADD COLUMN IF NOT EXISTS "Purpose" text NULL;""");
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "AppointmentReminders" (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "AppointmentId" integer NOT NULL,
                "Kind" integer NOT NULL,
                "Channel" integer NOT NULL,
                "StartsAtSnapshot" timestamp without time zone NOT NULL,
                "Status" integer NOT NULL,
                "AttemptCount" integer NOT NULL,
                "LastAttemptAt" timestamp without time zone NULL,
                "SentAt" timestamp without time zone NULL,
                "ProviderMessageId" text NULL,
                "Detail" text NULL,
                CONSTRAINT "FK_AppointmentReminders_Appointments_AppointmentId" FOREIGN KEY ("AppointmentId") REFERENCES "Appointments" ("Id") ON DELETE CASCADE
            );
            """);
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_AppointmentReminders_AppointmentId_Kind_Channel_StartsAtSnapshot"
            ON "AppointmentReminders" ("AppointmentId", "Kind", "Channel", "StartsAtSnapshot");
            """);
    }

    private static async Task EnsureCareReminderSchemaAsync(ApplicationDbContext db)
    {
        if (db.Database.IsSqlite())
        {
            var connection = db.Database.GetDbConnection();
            var wasOpen = connection.State == System.Data.ConnectionState.Open;
            if (!wasOpen)
                await connection.OpenAsync();

            try
            {
                var profileColumns = await ReadSqliteColumnsAsync(connection, "PatientProfiles");
                await TryAddColumnAsync(db, profileColumns, "MedicationRemindersEnabled",
                    """ALTER TABLE "PatientProfiles" ADD COLUMN "MedicationRemindersEnabled" INTEGER NOT NULL DEFAULT 1""");
                await TryAddColumnAsync(db, profileColumns, "ToDoRemindersEnabled",
                    """ALTER TABLE "PatientProfiles" ADD COLUMN "ToDoRemindersEnabled" INTEGER NOT NULL DEFAULT 1""");
                var medicationColumns = await ReadSqliteColumnsAsync(connection, "Medications");
                await TryAddColumnAsync(db, medicationColumns, "Days",
                    """ALTER TABLE "Medications" ADD COLUMN "Days" INTEGER NOT NULL DEFAULT 127""");
                var scheduleColumns = await ReadSqliteColumnsAsync(connection, "MedicationSchedules");
                await TryAddColumnAsync(db, scheduleColumns, "AdministerAt",
                    """ALTER TABLE "MedicationSchedules" ADD COLUMN "AdministerAt" TEXT NULL""");
                await db.Database.ExecuteSqlRawAsync(
                    """
                    CREATE TABLE IF NOT EXISTS "MedicationReminders" (
                        "Id" INTEGER NOT NULL CONSTRAINT "PK_MedicationReminders" PRIMARY KEY AUTOINCREMENT,
                        "UserId" TEXT NOT NULL,
                        "ScheduledDate" TEXT NOT NULL,
                        "TimeSlot" INTEGER NOT NULL,
                        "Status" INTEGER NOT NULL,
                        "AttemptCount" INTEGER NOT NULL,
                        "LastAttemptAt" TEXT NULL,
                        "SentAt" TEXT NULL,
                        "ProviderMessageId" TEXT NULL,
                        "Detail" TEXT NULL
                    );
                    """);
                await db.Database.ExecuteSqlRawAsync(
                    """
                    CREATE UNIQUE INDEX IF NOT EXISTS "IX_MedicationReminders_UserId_ScheduledDate_TimeSlot"
                    ON "MedicationReminders" ("UserId", "ScheduledDate", "TimeSlot");
                    """);
                await db.Database.ExecuteSqlRawAsync(
                    """
                    CREATE TABLE IF NOT EXISTS "ToDoReminders" (
                        "Id" INTEGER NOT NULL CONSTRAINT "PK_ToDoReminders" PRIMARY KEY AUTOINCREMENT,
                        "ToDoItemId" INTEGER NOT NULL,
                        "Kind" INTEGER NOT NULL,
                        "FinishBySnapshot" TEXT NOT NULL,
                        "Status" INTEGER NOT NULL,
                        "AttemptCount" INTEGER NOT NULL,
                        "LastAttemptAt" TEXT NULL,
                        "SentAt" TEXT NULL,
                        "ProviderMessageId" TEXT NULL,
                        "Detail" TEXT NULL,
                        CONSTRAINT "FK_ToDoReminders_ToDoItems_ToDoItemId" FOREIGN KEY ("ToDoItemId") REFERENCES "ToDoItems" ("Id") ON DELETE CASCADE
                    );
                    """);
                await db.Database.ExecuteSqlRawAsync(
                    """
                    CREATE UNIQUE INDEX IF NOT EXISTS "IX_ToDoReminders_ToDoItemId_Kind_FinishBySnapshot"
                    ON "ToDoReminders" ("ToDoItemId", "Kind", "FinishBySnapshot");
                    """);
            }
            finally
            {
                if (!wasOpen)
                    await connection.CloseAsync();
            }

            return;
        }

        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "PatientProfiles" ADD COLUMN IF NOT EXISTS "MedicationRemindersEnabled" boolean NOT NULL DEFAULT TRUE;""");
        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "PatientProfiles" ADD COLUMN IF NOT EXISTS "ToDoRemindersEnabled" boolean NOT NULL DEFAULT TRUE;""");
        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "Medications" ADD COLUMN IF NOT EXISTS "Days" integer NOT NULL DEFAULT 127;""");
        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "MedicationSchedules" ADD COLUMN IF NOT EXISTS "AdministerAt" time without time zone NULL;""");
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "MedicationReminders" (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "UserId" text NOT NULL,
                "ScheduledDate" date NOT NULL,
                "TimeSlot" integer NOT NULL,
                "Status" integer NOT NULL,
                "AttemptCount" integer NOT NULL,
                "LastAttemptAt" timestamp without time zone NULL,
                "SentAt" timestamp without time zone NULL,
                "ProviderMessageId" text NULL,
                "Detail" text NULL
            );
            """);
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_MedicationReminders_UserId_ScheduledDate_TimeSlot"
            ON "MedicationReminders" ("UserId", "ScheduledDate", "TimeSlot");
            """);
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "ToDoReminders" (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "ToDoItemId" integer NOT NULL,
                "Kind" integer NOT NULL,
                "FinishBySnapshot" timestamp without time zone NOT NULL,
                "Status" integer NOT NULL,
                "AttemptCount" integer NOT NULL,
                "LastAttemptAt" timestamp without time zone NULL,
                "SentAt" timestamp without time zone NULL,
                "ProviderMessageId" text NULL,
                "Detail" text NULL,
                CONSTRAINT "FK_ToDoReminders_ToDoItems_ToDoItemId" FOREIGN KEY ("ToDoItemId") REFERENCES "ToDoItems" ("Id") ON DELETE CASCADE
            );
            """);
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_ToDoReminders_ToDoItemId_Kind_FinishBySnapshot"
            ON "ToDoReminders" ("ToDoItemId", "Kind", "FinishBySnapshot");
            """);
    }

    private static async Task EnsureApplicationVoiceSchemaAsync(ApplicationDbContext db)
    {
        if (db.Database.IsSqlite())
        {
            var connection = db.Database.GetDbConnection();
            var wasOpen = connection.State == System.Data.ConnectionState.Open;
            if (!wasOpen)
                await connection.OpenAsync();

            try
            {
                var profileColumns = await ReadSqliteColumnsAsync(connection, "PatientProfiles");
                await TryAddColumnAsync(db, profileColumns, "ApplicationRemindersEnabled",
                    """ALTER TABLE "PatientProfiles" ADD COLUMN "ApplicationRemindersEnabled" INTEGER NOT NULL DEFAULT 1""");
                await db.Database.ExecuteSqlRawAsync(
                    """
                    CREATE TABLE IF NOT EXISTS "ApplicationVoiceReminders" (
                        "Id" INTEGER NOT NULL CONSTRAINT "PK_ApplicationVoiceReminders" PRIMARY KEY AUTOINCREMENT,
                        "UserId" TEXT NOT NULL,
                        "ReminderKey" TEXT NOT NULL,
                        "Status" INTEGER NOT NULL,
                        "AttemptCount" INTEGER NOT NULL,
                        "LastAttemptAt" TEXT NULL,
                        "SpokenAt" TEXT NULL
                    );
                    """);
                await db.Database.ExecuteSqlRawAsync(
                    """
                    CREATE UNIQUE INDEX IF NOT EXISTS "IX_ApplicationVoiceReminders_UserId_ReminderKey"
                    ON "ApplicationVoiceReminders" ("UserId", "ReminderKey");
                    """);
            }
            finally
            {
                if (!wasOpen)
                    await connection.CloseAsync();
            }

            return;
        }

        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "PatientProfiles" ADD COLUMN IF NOT EXISTS "ApplicationRemindersEnabled" boolean NOT NULL DEFAULT TRUE;""");
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "ApplicationVoiceReminders" (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "UserId" text NOT NULL,
                "ReminderKey" character varying(120) NOT NULL,
                "Status" integer NOT NULL,
                "AttemptCount" integer NOT NULL,
                "LastAttemptAt" timestamp without time zone NULL,
                "SpokenAt" timestamp without time zone NULL
            );
            """);
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_ApplicationVoiceReminders_UserId_ReminderKey"
            ON "ApplicationVoiceReminders" ("UserId", "ReminderKey");
            """);
    }

    private static async Task<HashSet<string>> ReadSqliteColumnsAsync(System.Data.Common.DbConnection connection, string table)
    {
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = $"SELECT name FROM pragma_table_info('{table}')";
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            columns.Add(reader.GetString(0));
        return columns;
    }

    private static async Task EnsureProfilePhotoColumnsAsync(ApplicationDbContext db)
    {
        var connection = db.Database.GetDbConnection();
        var wasOpen = connection.State == System.Data.ConnectionState.Open;
        if (!wasOpen)
            await connection.OpenAsync();

        try
        {
            var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = "SELECT name FROM pragma_table_info('PatientProfiles')";
                await using var reader = await cmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                    columns.Add(reader.GetString(0));
            }

            await TryAddColumnAsync(db, columns, "ProfilePhotoData",
                """ALTER TABLE "PatientProfiles" ADD COLUMN "ProfilePhotoData" BLOB NULL""");
            await TryAddColumnAsync(db, columns, "ProfilePhotoContentType",
                """ALTER TABLE "PatientProfiles" ADD COLUMN "ProfilePhotoContentType" TEXT NULL""");
            await TryAddColumnAsync(db, columns, "ProfilePhotoUpdatedAt",
                """ALTER TABLE "PatientProfiles" ADD COLUMN "ProfilePhotoUpdatedAt" TEXT NULL""");
        }
        finally
        {
            if (!wasOpen)
                await connection.CloseAsync();
        }
    }

    private static async Task EnsureOnboardingColumnsAsync(ApplicationDbContext db)
    {
        if (db.Database.IsSqlite())
        {
            var connection = db.Database.GetDbConnection();
            var wasOpen = connection.State == System.Data.ConnectionState.Open;
            if (!wasOpen)
                await connection.OpenAsync();

            try
            {
                var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                await using (var cmd = connection.CreateCommand())
                {
                    cmd.CommandText = "SELECT name FROM pragma_table_info('PatientProfiles')";
                    await using var reader = await cmd.ExecuteReaderAsync();
                    while (await reader.ReadAsync())
                        columns.Add(reader.GetString(0));
                }

                await TryAddColumnAsync(db, columns, "HasCompletedOnboarding",
                    """ALTER TABLE "PatientProfiles" ADD COLUMN "HasCompletedOnboarding" INTEGER NOT NULL DEFAULT 0""");
                await TryAddColumnAsync(db, columns, "OnboardingCompletedAt",
                    """ALTER TABLE "PatientProfiles" ADD COLUMN "OnboardingCompletedAt" TEXT NULL""");
            }
            finally
            {
                if (!wasOpen)
                    await connection.CloseAsync();
            }

            return;
        }

        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "PatientProfiles"
            ADD COLUMN IF NOT EXISTS "HasCompletedOnboarding" BOOLEAN NOT NULL DEFAULT FALSE;
            """);
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "PatientProfiles"
            ADD COLUMN IF NOT EXISTS "OnboardingCompletedAt" TIMESTAMP WITHOUT TIME ZONE NULL;
            """);
    }

    private static async Task EnsurePolicyAcceptanceColumnsAsync(ApplicationDbContext db)
    {
        if (db.Database.IsSqlite())
        {
            var connection = db.Database.GetDbConnection();
            var wasOpen = connection.State == System.Data.ConnectionState.Open;
            if (!wasOpen)
                await connection.OpenAsync();

            try
            {
                var columns = await ReadSqliteColumnsAsync(connection, "PatientProfiles");
                await TryAddColumnAsync(db, columns, "PrivacyPolicyAcceptedAt",
                    """ALTER TABLE "PatientProfiles" ADD COLUMN "PrivacyPolicyAcceptedAt" TEXT NULL""");
                await TryAddColumnAsync(db, columns, "HipaaNoticeAcceptedAt",
                    """ALTER TABLE "PatientProfiles" ADD COLUMN "HipaaNoticeAcceptedAt" TEXT NULL""");
            }
            finally
            {
                if (!wasOpen)
                    await connection.CloseAsync();
            }

            return;
        }

        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "PatientProfiles" ADD COLUMN IF NOT EXISTS "PrivacyPolicyAcceptedAt" TIMESTAMP WITHOUT TIME ZONE NULL;""");
        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "PatientProfiles" ADD COLUMN IF NOT EXISTS "HipaaNoticeAcceptedAt" TIMESTAMP WITHOUT TIME ZONE NULL;""");
    }

    private static async Task EnsureSmsConsentColumnsAsync(ApplicationDbContext db)
    {
        if (db.Database.IsSqlite())
        {
            var connection = db.Database.GetDbConnection();
            var wasOpen = connection.State == System.Data.ConnectionState.Open;
            if (!wasOpen)
                await connection.OpenAsync();

            try
            {
                var columns = await ReadSqliteColumnsAsync(connection, "PatientProfiles");
                await TryAddColumnAsync(db, columns, "SmsConsentAcceptedAt",
                    """ALTER TABLE "PatientProfiles" ADD COLUMN "SmsConsentAcceptedAt" TEXT NULL""");
                await TryAddColumnAsync(db, columns, "SmsConsentPhone",
                    """ALTER TABLE "PatientProfiles" ADD COLUMN "SmsConsentPhone" TEXT NULL""");
            }
            finally
            {
                if (!wasOpen)
                    await connection.CloseAsync();
            }

            return;
        }

        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "PatientProfiles" ADD COLUMN IF NOT EXISTS "SmsConsentAcceptedAt" TIMESTAMP WITHOUT TIME ZONE NULL;""");
        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "PatientProfiles" ADD COLUMN IF NOT EXISTS "SmsConsentPhone" TEXT NULL;""");
    }

    private static async Task EnsureFamilyContactColumnsAsync(ApplicationDbContext db)
    {
        if (db.Database.IsSqlite())
        {
            var connection = db.Database.GetDbConnection();
            var wasOpen = connection.State == System.Data.ConnectionState.Open;
            if (!wasOpen)
                await connection.OpenAsync();

            try
            {
                var columns = await ReadSqliteColumnsAsync(connection, "PatientProfiles");
                await TryAddColumnAsync(db, columns, "FamilyContactName",
                    """ALTER TABLE "PatientProfiles" ADD COLUMN "FamilyContactName" TEXT NULL""");
                await TryAddColumnAsync(db, columns, "FamilyContactPhone",
                    """ALTER TABLE "PatientProfiles" ADD COLUMN "FamilyContactPhone" TEXT NULL""");
                await TryAddColumnAsync(db, columns, "FamilyContactPhotoContentType",
                    """ALTER TABLE "PatientProfiles" ADD COLUMN "FamilyContactPhotoContentType" TEXT NULL""");
                await TryAddColumnAsync(db, columns, "FamilyContactPhotoData",
                    """ALTER TABLE "PatientProfiles" ADD COLUMN "FamilyContactPhotoData" BLOB NULL""");
                await TryAddColumnAsync(db, columns, "FamilyContactPhotoUpdatedAt",
                    """ALTER TABLE "PatientProfiles" ADD COLUMN "FamilyContactPhotoUpdatedAt" TEXT NULL""");
            }
            finally
            {
                if (!wasOpen)
                    await connection.CloseAsync();
            }

            return;
        }

        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "PatientProfiles" ADD COLUMN IF NOT EXISTS "FamilyContactName" TEXT NULL;""");
        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "PatientProfiles" ADD COLUMN IF NOT EXISTS "FamilyContactPhone" TEXT NULL;""");
        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "PatientProfiles" ADD COLUMN IF NOT EXISTS "FamilyContactPhotoContentType" TEXT NULL;""");
        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "PatientProfiles" ADD COLUMN IF NOT EXISTS "FamilyContactPhotoData" BYTEA NULL;""");
        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "PatientProfiles" ADD COLUMN IF NOT EXISTS "FamilyContactPhotoUpdatedAt" TIMESTAMP WITHOUT TIME ZONE NULL;""");
    }

    private static async Task EnsureDashboardLayoutsTableAsync(ApplicationDbContext db)
    {
        if (db.Database.IsSqlite())
        {
            await db.Database.ExecuteSqlRawAsync(
                """
                CREATE TABLE IF NOT EXISTS "UserDashboardLayouts" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_UserDashboardLayouts" PRIMARY KEY AUTOINCREMENT,
                    "UserId" TEXT NOT NULL,
                    "LayoutJson" TEXT NOT NULL,
                    "UpdatedAt" TEXT NOT NULL,
                    CONSTRAINT "FK_UserDashboardLayouts_AspNetUsers_UserId" FOREIGN KEY ("UserId") REFERENCES "AspNetUsers" ("Id") ON DELETE CASCADE
                );
                """);
            await db.Database.ExecuteSqlRawAsync(
                """CREATE UNIQUE INDEX IF NOT EXISTS "IX_UserDashboardLayouts_UserId" ON "UserDashboardLayouts" ("UserId");""");
            return;
        }

        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "UserDashboardLayouts" (
                "Id" SERIAL PRIMARY KEY,
                "UserId" TEXT NOT NULL,
                "LayoutJson" TEXT NOT NULL,
                "UpdatedAt" TIMESTAMP WITHOUT TIME ZONE NOT NULL,
                CONSTRAINT "FK_UserDashboardLayouts_AspNetUsers_UserId" FOREIGN KEY ("UserId") REFERENCES "AspNetUsers" ("Id") ON DELETE CASCADE
            );
            """);
        await db.Database.ExecuteSqlRawAsync(
            """CREATE UNIQUE INDEX IF NOT EXISTS "IX_UserDashboardLayouts_UserId" ON "UserDashboardLayouts" ("UserId");""");
    }

    private static async Task EnsureToDoItemsTableAsync(ApplicationDbContext db)
    {
        if (db.Database.IsSqlite())
        {
            await db.Database.ExecuteSqlRawAsync(
                """
                CREATE TABLE IF NOT EXISTS "ToDoItems" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_ToDoItems" PRIMARY KEY AUTOINCREMENT,
                    "UserId" TEXT NOT NULL,
                    "Description" TEXT NOT NULL,
                    "FinishBy" TEXT NOT NULL,
                    "Priority" INTEGER NOT NULL,
                    "Notes" TEXT NULL,
                    "IsDone" INTEGER NOT NULL,
                    CONSTRAINT "FK_ToDoItems_AspNetUsers_UserId" FOREIGN KEY ("UserId") REFERENCES "AspNetUsers" ("Id") ON DELETE CASCADE
                );
                """);
            await db.Database.ExecuteSqlRawAsync(
                """CREATE INDEX IF NOT EXISTS "IX_ToDoItems_UserId_FinishBy" ON "ToDoItems" ("UserId", "FinishBy");""");
            return;
        }

        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "ToDoItems" (
                "Id" SERIAL PRIMARY KEY,
                "UserId" TEXT NOT NULL,
                "Description" TEXT NOT NULL,
                "FinishBy" TIMESTAMP WITHOUT TIME ZONE NOT NULL,
                "Priority" INTEGER NOT NULL,
                "Notes" TEXT NULL,
                "IsDone" BOOLEAN NOT NULL,
                CONSTRAINT "FK_ToDoItems_AspNetUsers_UserId" FOREIGN KEY ("UserId") REFERENCES "AspNetUsers" ("Id") ON DELETE CASCADE
            );
            """);
        await db.Database.ExecuteSqlRawAsync(
            """CREATE INDEX IF NOT EXISTS "IX_ToDoItems_UserId_FinishBy" ON "ToDoItems" ("UserId", "FinishBy");""");
    }

    private static async Task EnsureScheduleSeatsTableAsync(ApplicationDbContext db)
    {
        if (db.Database.IsSqlite())
        {
            await db.Database.ExecuteSqlRawAsync(
                """
                CREATE TABLE IF NOT EXISTS "ScheduleSeats" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_ScheduleSeats" PRIMARY KEY AUTOINCREMENT,
                    "DoctorUserId" TEXT NOT NULL,
                    "StartsAt" TEXT NOT NULL,
                    "EndsAt" TEXT NOT NULL,
                    "Status" INTEGER NOT NULL,
                    "PatientUserId" TEXT NULL,
                    "PatientConfirmed" INTEGER NOT NULL,
                    "DoctorConfirmed" INTEGER NOT NULL,
                    "Purpose" TEXT NULL,
                    "AppointmentId" INTEGER NULL,
                    "UpdatedAt" TEXT NOT NULL
                );
                """);
            await db.Database.ExecuteSqlRawAsync(
                """CREATE UNIQUE INDEX IF NOT EXISTS "IX_ScheduleSeats_DoctorUserId_StartsAt" ON "ScheduleSeats" ("DoctorUserId", "StartsAt");""");
            await db.Database.ExecuteSqlRawAsync(
                """CREATE INDEX IF NOT EXISTS "IX_ScheduleSeats_PatientUserId" ON "ScheduleSeats" ("PatientUserId");""");
            await db.Database.ExecuteSqlRawAsync(
                """CREATE INDEX IF NOT EXISTS "IX_ScheduleSeats_AppointmentId" ON "ScheduleSeats" ("AppointmentId");""");
            return;
        }

        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "ScheduleSeats" (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "DoctorUserId" text NOT NULL,
                "StartsAt" timestamp without time zone NOT NULL,
                "EndsAt" timestamp without time zone NOT NULL,
                "Status" integer NOT NULL,
                "PatientUserId" text NULL,
                "PatientConfirmed" boolean NOT NULL,
                "DoctorConfirmed" boolean NOT NULL,
                "Purpose" text NULL,
                "AppointmentId" integer NULL,
                "UpdatedAt" timestamp without time zone NOT NULL
            );
            """);
        await db.Database.ExecuteSqlRawAsync(
            """CREATE UNIQUE INDEX IF NOT EXISTS "IX_ScheduleSeats_DoctorUserId_StartsAt" ON "ScheduleSeats" ("DoctorUserId", "StartsAt");""");
        await db.Database.ExecuteSqlRawAsync(
            """CREATE INDEX IF NOT EXISTS "IX_ScheduleSeats_PatientUserId" ON "ScheduleSeats" ("PatientUserId");""");
        await db.Database.ExecuteSqlRawAsync(
            """CREATE INDEX IF NOT EXISTS "IX_ScheduleSeats_AppointmentId" ON "ScheduleSeats" ("AppointmentId");""");
    }

    private static async Task EnsureMonitorColumnsAsync(ApplicationDbContext db)
    {
        if (db.Database.IsSqlite())
        {
            var connection = db.Database.GetDbConnection();
            var wasOpen = connection.State == System.Data.ConnectionState.Open;
            if (!wasOpen)
                await connection.OpenAsync();

            try
            {
                var columns = await ReadSqliteColumnsAsync(connection, "PatientProfiles");
                await TryAddColumnAsync(db, columns, "MonitorAccessCode",
                    """ALTER TABLE "PatientProfiles" ADD COLUMN "MonitorAccessCode" TEXT NULL""");
                await TryAddColumnAsync(db, columns, "MonitorLinkToken",
                    """ALTER TABLE "PatientProfiles" ADD COLUMN "MonitorLinkToken" TEXT NULL""");
            }
            finally
            {
                if (!wasOpen)
                    await connection.CloseAsync();
            }
        }
        else
        {
            await db.Database.ExecuteSqlRawAsync(
                """ALTER TABLE "PatientProfiles" ADD COLUMN IF NOT EXISTS "MonitorAccessCode" TEXT NULL;""");
            await db.Database.ExecuteSqlRawAsync(
                """ALTER TABLE "PatientProfiles" ADD COLUMN IF NOT EXISTS "MonitorLinkToken" TEXT NULL;""");
        }

        await db.Database.ExecuteSqlRawAsync(
            """CREATE UNIQUE INDEX IF NOT EXISTS "IX_PatientProfiles_MonitorLinkToken" ON "PatientProfiles" ("MonitorLinkToken");""");
    }

    private static async Task EnsureDoctorCredentialColumnsAsync(ApplicationDbContext db)
    {
        if (db.Database.IsSqlite())
        {
            var connection = db.Database.GetDbConnection();
            var wasOpen = connection.State == System.Data.ConnectionState.Open;
            if (!wasOpen)
                await connection.OpenAsync();

            try
            {
                var existing = await ReadSqliteColumnsAsync(connection, "AspNetUsers");
                await TryAddColumnAsync(db, existing, "Specialty",
                    """ALTER TABLE "AspNetUsers" ADD COLUMN "Specialty" TEXT NULL""");
                await TryAddColumnAsync(db, existing, "ClinicAddress",
                    """ALTER TABLE "AspNetUsers" ADD COLUMN "ClinicAddress" TEXT NULL""");
                await TryAddColumnAsync(db, existing, "MedicalSchool",
                    """ALTER TABLE "AspNetUsers" ADD COLUMN "MedicalSchool" TEXT NULL""");
                await TryAddColumnAsync(db, existing, "LicenseState",
                    """ALTER TABLE "AspNetUsers" ADD COLUMN "LicenseState" TEXT NULL""");
                await TryAddColumnAsync(db, existing, "LicenseNumber",
                    """ALTER TABLE "AspNetUsers" ADD COLUMN "LicenseNumber" TEXT NULL""");
                await TryAddColumnAsync(db, existing, "Npi",
                    """ALTER TABLE "AspNetUsers" ADD COLUMN "Npi" TEXT NULL""");
            }
            finally
            {
                if (!wasOpen)
                    await connection.CloseAsync();
            }

            return;
        }

        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "AspNetUsers" ADD COLUMN IF NOT EXISTS "Specialty" text NULL;""");
        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "AspNetUsers" ADD COLUMN IF NOT EXISTS "ClinicAddress" text NULL;""");
        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "AspNetUsers" ADD COLUMN IF NOT EXISTS "MedicalSchool" text NULL;""");
        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "AspNetUsers" ADD COLUMN IF NOT EXISTS "LicenseState" text NULL;""");
        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "AspNetUsers" ADD COLUMN IF NOT EXISTS "LicenseNumber" text NULL;""");
        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "AspNetUsers" ADD COLUMN IF NOT EXISTS "Npi" text NULL;""");
    }

    private static async Task EnsurePrescriptionDispatchSchemaAsync(ApplicationDbContext db)
    {
        if (db.Database.IsSqlite())
        {
            await db.Database.ExecuteSqlRawAsync(
                """
                CREATE TABLE IF NOT EXISTS "PrescriptionDispatches" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_PrescriptionDispatches" PRIMARY KEY AUTOINCREMENT,
                    "MedicationId" INTEGER NOT NULL,
                    "PatientUserId" TEXT NOT NULL,
                    "DoctorUserId" TEXT NOT NULL,
                    "Channel" TEXT NOT NULL,
                    "Chain" TEXT NULL,
                    "Destination" TEXT NOT NULL,
                    "PharmacyNpi" TEXT NULL,
                    "Sent" INTEGER NOT NULL,
                    "Detail" TEXT NOT NULL,
                    "CreatedAt" TEXT NOT NULL,
                    CONSTRAINT "FK_PrescriptionDispatches_Medications_MedicationId" FOREIGN KEY ("MedicationId") REFERENCES "Medications" ("Id") ON DELETE CASCADE
                );
                """);
        }
        else
        {
            await db.Database.ExecuteSqlRawAsync(
                """
                CREATE TABLE IF NOT EXISTS "PrescriptionDispatches" (
                    "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                    "MedicationId" integer NOT NULL,
                    "PatientUserId" text NOT NULL,
                    "DoctorUserId" text NOT NULL,
                    "Channel" text NOT NULL,
                    "Chain" text NULL,
                    "Destination" text NOT NULL,
                    "PharmacyNpi" text NULL,
                    "Sent" boolean NOT NULL,
                    "Detail" text NOT NULL,
                    "CreatedAt" timestamp without time zone NOT NULL,
                    CONSTRAINT "FK_PrescriptionDispatches_Medications_MedicationId" FOREIGN KEY ("MedicationId") REFERENCES "Medications" ("Id") ON DELETE CASCADE
                );
                """);
        }

        await db.Database.ExecuteSqlRawAsync(
            """CREATE INDEX IF NOT EXISTS "IX_PrescriptionDispatches_MedicationId_CreatedAt" ON "PrescriptionDispatches" ("MedicationId", "CreatedAt");""");
        await db.Database.ExecuteSqlRawAsync(
            """CREATE INDEX IF NOT EXISTS "IX_PrescriptionDispatches_PatientUserId_CreatedAt" ON "PrescriptionDispatches" ("PatientUserId", "CreatedAt");""");
    }

    private static async Task EnsureChartAccessSchemaAsync(ApplicationDbContext db)
    {
        if (db.Database.IsSqlite())
        {
            await db.Database.ExecuteSqlRawAsync(
                """
                CREATE TABLE IF NOT EXISTS "ChartAccessRequests" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_ChartAccessRequests" PRIMARY KEY AUTOINCREMENT,
                    "DoctorUserId" TEXT NOT NULL,
                    "PatientUserId" TEXT NULL,
                    "RequestedName" TEXT NOT NULL,
                    "RequestedDateOfBirth" TEXT NULL,
                    "Lab" INTEGER NOT NULL,
                    "BloodPressure" INTEGER NOT NULL,
                    "Sugar" INTEGER NOT NULL,
                    "Medication" INTEGER NOT NULL DEFAULT 0,
                    "ToDo" INTEGER NOT NULL DEFAULT 0,
                    "Doctors" INTEGER NOT NULL DEFAULT 0,
                    "Status" INTEGER NOT NULL,
                    "CodeSalt" TEXT NULL,
                    "CodeHash" TEXT NULL,
                    "CodeExpiresAt" TEXT NULL,
                    "CodeAttempts" INTEGER NOT NULL,
                    "CreatedAt" TEXT NOT NULL,
                    "ResolvedAt" TEXT NULL,
                    CONSTRAINT "FK_ChartAccessRequests_AspNetUsers_DoctorUserId" FOREIGN KEY ("DoctorUserId") REFERENCES "AspNetUsers" ("Id") ON DELETE CASCADE,
                    CONSTRAINT "FK_ChartAccessRequests_AspNetUsers_PatientUserId" FOREIGN KEY ("PatientUserId") REFERENCES "AspNetUsers" ("Id") ON DELETE CASCADE
                );
                """);
            await db.Database.ExecuteSqlRawAsync(
                """
                CREATE TABLE IF NOT EXISTS "ChartAccessGrants" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_ChartAccessGrants" PRIMARY KEY AUTOINCREMENT,
                    "DoctorUserId" TEXT NOT NULL,
                    "PatientUserId" TEXT NOT NULL,
                    "Lab" INTEGER NOT NULL,
                    "BloodPressure" INTEGER NOT NULL,
                    "Sugar" INTEGER NOT NULL,
                    "Medication" INTEGER NOT NULL DEFAULT 0,
                    "ToDo" INTEGER NOT NULL DEFAULT 0,
                    "Doctors" INTEGER NOT NULL DEFAULT 0,
                    "ApprovedAt" TEXT NOT NULL,
                    "RevokedAt" TEXT NULL,
                    CONSTRAINT "FK_ChartAccessGrants_AspNetUsers_DoctorUserId" FOREIGN KEY ("DoctorUserId") REFERENCES "AspNetUsers" ("Id") ON DELETE CASCADE,
                    CONSTRAINT "FK_ChartAccessGrants_AspNetUsers_PatientUserId" FOREIGN KEY ("PatientUserId") REFERENCES "AspNetUsers" ("Id") ON DELETE CASCADE
                );
                """);
        }
        else
        {
            await db.Database.ExecuteSqlRawAsync(
                """
                CREATE TABLE IF NOT EXISTS "ChartAccessRequests" (
                    "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                    "DoctorUserId" text NOT NULL,
                    "PatientUserId" text NULL,
                    "RequestedName" text NOT NULL,
                    "RequestedDateOfBirth" text NULL,
                    "Lab" integer NOT NULL,
                    "BloodPressure" integer NOT NULL,
                    "Sugar" integer NOT NULL,
                    "Medication" integer NOT NULL DEFAULT 0,
                    "ToDo" integer NOT NULL DEFAULT 0,
                    "Doctors" integer NOT NULL DEFAULT 0,
                    "Status" integer NOT NULL,
                    "CodeSalt" text NULL,
                    "CodeHash" text NULL,
                    "CodeExpiresAt" timestamp without time zone NULL,
                    "CodeAttempts" integer NOT NULL,
                    "CreatedAt" timestamp without time zone NOT NULL,
                    "ResolvedAt" timestamp without time zone NULL,
                    CONSTRAINT "FK_ChartAccessRequests_AspNetUsers_DoctorUserId" FOREIGN KEY ("DoctorUserId") REFERENCES "AspNetUsers" ("Id") ON DELETE CASCADE,
                    CONSTRAINT "FK_ChartAccessRequests_AspNetUsers_PatientUserId" FOREIGN KEY ("PatientUserId") REFERENCES "AspNetUsers" ("Id") ON DELETE CASCADE
                );
                """);
            await db.Database.ExecuteSqlRawAsync(
                """
                CREATE TABLE IF NOT EXISTS "ChartAccessGrants" (
                    "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                    "DoctorUserId" text NOT NULL,
                    "PatientUserId" text NOT NULL,
                    "Lab" integer NOT NULL,
                    "BloodPressure" integer NOT NULL,
                    "Sugar" integer NOT NULL,
                    "Medication" integer NOT NULL DEFAULT 0,
                    "ToDo" integer NOT NULL DEFAULT 0,
                    "Doctors" integer NOT NULL DEFAULT 0,
                    "ApprovedAt" timestamp without time zone NOT NULL,
                    "RevokedAt" timestamp without time zone NULL,
                    CONSTRAINT "FK_ChartAccessGrants_AspNetUsers_DoctorUserId" FOREIGN KEY ("DoctorUserId") REFERENCES "AspNetUsers" ("Id") ON DELETE CASCADE,
                    CONSTRAINT "FK_ChartAccessGrants_AspNetUsers_PatientUserId" FOREIGN KEY ("PatientUserId") REFERENCES "AspNetUsers" ("Id") ON DELETE CASCADE
                );
                """);
        }

        await db.Database.ExecuteSqlRawAsync(
            """CREATE INDEX IF NOT EXISTS "IX_ChartAccessRequests_DoctorUserId_Status" ON "ChartAccessRequests" ("DoctorUserId", "Status");""");
        await db.Database.ExecuteSqlRawAsync(
            """CREATE INDEX IF NOT EXISTS "IX_ChartAccessRequests_PatientUserId_Status" ON "ChartAccessRequests" ("PatientUserId", "Status");""");
        await db.Database.ExecuteSqlRawAsync(
            """CREATE UNIQUE INDEX IF NOT EXISTS "IX_ChartAccessGrants_DoctorUserId_PatientUserId" ON "ChartAccessGrants" ("DoctorUserId", "PatientUserId");""");
        await db.Database.ExecuteSqlRawAsync(
            """CREATE INDEX IF NOT EXISTS "IX_ChartAccessGrants_PatientUserId" ON "ChartAccessGrants" ("PatientUserId");""");
        await EnsureChartAccessMedicationColumnAsync(db);
        await EnsureChartAccessDoctorTodoColumnsAsync(db);
    }

    private static async Task EnsureChartAccessDoctorTodoColumnsAsync(ApplicationDbContext db)
    {
        if (db.Database.IsSqlite())
        {
            var connection = db.Database.GetDbConnection();
            var wasOpen = connection.State == System.Data.ConnectionState.Open;
            if (!wasOpen)
                await connection.OpenAsync();

            try
            {
                var requests = await ReadSqliteColumnsAsync(connection, "ChartAccessRequests");
                await TryAddColumnAsync(db, requests, "ToDo",
                    """ALTER TABLE "ChartAccessRequests" ADD COLUMN "ToDo" INTEGER NOT NULL DEFAULT 0""");
                await TryAddColumnAsync(db, requests, "Doctors",
                    """ALTER TABLE "ChartAccessRequests" ADD COLUMN "Doctors" INTEGER NOT NULL DEFAULT 0""");
                var grants = await ReadSqliteColumnsAsync(connection, "ChartAccessGrants");
                await TryAddColumnAsync(db, grants, "ToDo",
                    """ALTER TABLE "ChartAccessGrants" ADD COLUMN "ToDo" INTEGER NOT NULL DEFAULT 0""");
                await TryAddColumnAsync(db, grants, "Doctors",
                    """ALTER TABLE "ChartAccessGrants" ADD COLUMN "Doctors" INTEGER NOT NULL DEFAULT 0""");
            }
            finally
            {
                if (!wasOpen)
                    await connection.CloseAsync();
            }

            return;
        }

        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "ChartAccessRequests" ADD COLUMN IF NOT EXISTS "ToDo" integer NOT NULL DEFAULT 0;""");
        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "ChartAccessRequests" ADD COLUMN IF NOT EXISTS "Doctors" integer NOT NULL DEFAULT 0;""");
        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "ChartAccessGrants" ADD COLUMN IF NOT EXISTS "ToDo" integer NOT NULL DEFAULT 0;""");
        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "ChartAccessGrants" ADD COLUMN IF NOT EXISTS "Doctors" integer NOT NULL DEFAULT 0;""");
    }

    private static async Task EnsureChartAccessMedicationColumnAsync(ApplicationDbContext db)
    {
        if (db.Database.IsSqlite())
        {
            var connection = db.Database.GetDbConnection();
            var wasOpen = connection.State == System.Data.ConnectionState.Open;
            if (!wasOpen)
                await connection.OpenAsync();

            try
            {
                var requests = await ReadSqliteColumnsAsync(connection, "ChartAccessRequests");
                await TryAddColumnAsync(db, requests, "Medication",
                    """ALTER TABLE "ChartAccessRequests" ADD COLUMN "Medication" INTEGER NOT NULL DEFAULT 0""");
                var grants = await ReadSqliteColumnsAsync(connection, "ChartAccessGrants");
                await TryAddColumnAsync(db, grants, "Medication",
                    """ALTER TABLE "ChartAccessGrants" ADD COLUMN "Medication" INTEGER NOT NULL DEFAULT 0""");
            }
            finally
            {
                if (!wasOpen)
                    await connection.CloseAsync();
            }

            return;
        }

        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "ChartAccessRequests" ADD COLUMN IF NOT EXISTS "Medication" integer NOT NULL DEFAULT 0;""");
        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "ChartAccessGrants" ADD COLUMN IF NOT EXISTS "Medication" integer NOT NULL DEFAULT 0;""");
    }

    private static async Task EnsureDemoVisitGrantAsync(ApplicationDbContext db, string doctorId, string patientId)
    {
        var existing = await db.ChartAccessGrants.FirstOrDefaultAsync(grant =>
            grant.DoctorUserId == doctorId && grant.PatientUserId == patientId);
        if (existing is not null)
        {
            if (existing.Medication != ChartAccessLevel.Update)
            {
                existing.Medication = ChartAccessLevel.Update;
                await db.SaveChangesAsync();
            }

            return;
        }

        db.ChartAccessGrants.Add(new ChartAccessGrant
        {
            DoctorUserId = doctorId,
            PatientUserId = patientId,
            Lab = ChartAccessLevel.Update,
            BloodPressure = ChartAccessLevel.View,
            Sugar = ChartAccessLevel.View,
            Medication = ChartAccessLevel.Update,
            ApprovedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
    }

    private static async Task EnsureVirtualVisitSchemaAsync(ApplicationDbContext db)
    {
        if (db.Database.IsSqlite())
        {
            var connection = db.Database.GetDbConnection();
            var wasOpen = connection.State == System.Data.ConnectionState.Open;
            if (!wasOpen)
                await connection.OpenAsync();

            try
            {
                var columns = await ReadSqliteColumnsAsync(connection, "LabReports");
                await TryAddColumnAsync(db, columns, "Status",
                    """ALTER TABLE "LabReports" ADD COLUMN "Status" TEXT NULL""");
                await TryAddColumnAsync(db, columns, "OrderingDoctorName",
                    """ALTER TABLE "LabReports" ADD COLUMN "OrderingDoctorName" TEXT NULL""");
                await TryAddColumnAsync(db, columns, "OrderedAt",
                    """ALTER TABLE "LabReports" ADD COLUMN "OrderedAt" TEXT NULL""");
                await TryAddColumnAsync(db, columns, "OrderedTestCodes",
                    """ALTER TABLE "LabReports" ADD COLUMN "OrderedTestCodes" TEXT NULL""");
            }
            finally
            {
                if (!wasOpen)
                    await connection.CloseAsync();
            }

            await CreateSqliteVisitTableAsync(db, "ClinicalNotes", """
                "AuthorName" TEXT NOT NULL,
                "Body" TEXT NOT NULL,
                "CreatedAt" TEXT NOT NULL,
                "Section" TEXT NOT NULL DEFAULT 'Doctor',
                "AuthorUserId" TEXT NOT NULL DEFAULT '',
                "AuthorRole" TEXT NOT NULL DEFAULT 'Doctor'
                """);
            await CreateSqliteVisitTableAsync(db, "VisitMessages", """
                "SenderUserId" TEXT NOT NULL,
                "Body" TEXT NOT NULL,
                "SentAt" TEXT NOT NULL
                """);
            await CreateSqliteVisitTableAsync(db, "VideoVisits", """
                "DoctorName" TEXT NOT NULL,
                "Specialty" TEXT NULL,
                "CreatedAt" TEXT NOT NULL,
                "StartedAt" TEXT NULL,
                "EndedAt" TEXT NULL,
                "Status" TEXT NOT NULL
                """);
            await CreateSqliteVisitTableAsync(db, "AfterVisitSummaries", """
                "AuthorName" TEXT NOT NULL,
                "Body" TEXT NOT NULL,
                "CreatedAt" TEXT NOT NULL
                """);
            await CreateSqliteVisitTableAsync(db, "ReferralOrders", """
                "AuthorName" TEXT NOT NULL,
                "Specialty" TEXT NOT NULL,
                "ClinicianName" TEXT NULL,
                "Reason" TEXT NOT NULL,
                "CreatedAt" TEXT NOT NULL
                """);
            await CreateSqliteVisitTableAsync(db, "MedicalTranscripts", """
                "DoctorName" TEXT NOT NULL,
                "VideoVisitId" INTEGER NULL,
                "Body" TEXT NOT NULL,
                "Status" TEXT NOT NULL,
                "PatientCanView" INTEGER NOT NULL DEFAULT 1,
                "CreatedAt" TEXT NOT NULL,
                "UpdatedAt" TEXT NOT NULL,
                "EmailedAt" TEXT NULL
                """);
        }
        else
        {
            await db.Database.ExecuteSqlRawAsync(
                """ALTER TABLE "LabReports" ADD COLUMN IF NOT EXISTS "Status" text NULL;""");
            await db.Database.ExecuteSqlRawAsync(
                """ALTER TABLE "LabReports" ADD COLUMN IF NOT EXISTS "OrderingDoctorName" text NULL;""");
            await db.Database.ExecuteSqlRawAsync(
                """ALTER TABLE "LabReports" ADD COLUMN IF NOT EXISTS "OrderedAt" timestamp without time zone NULL;""");
            await db.Database.ExecuteSqlRawAsync(
                """ALTER TABLE "LabReports" ADD COLUMN IF NOT EXISTS "OrderedTestCodes" text NULL;""");

            await CreatePostgresVisitTableAsync(db, "ClinicalNotes", """
                "AuthorName" text NOT NULL,
                "Body" text NOT NULL,
                "CreatedAt" timestamp without time zone NOT NULL,
                "Section" text NOT NULL DEFAULT 'Doctor',
                "AuthorUserId" text NOT NULL DEFAULT '',
                "AuthorRole" text NOT NULL DEFAULT 'Doctor'
                """);
            await CreatePostgresVisitTableAsync(db, "VisitMessages", """
                "SenderUserId" text NOT NULL,
                "Body" text NOT NULL,
                "SentAt" timestamp without time zone NOT NULL
                """);
            await CreatePostgresVisitTableAsync(db, "VideoVisits", """
                "DoctorName" text NOT NULL,
                "Specialty" text NULL,
                "CreatedAt" timestamp without time zone NOT NULL,
                "StartedAt" timestamp without time zone NULL,
                "EndedAt" timestamp without time zone NULL,
                "Status" text NOT NULL
                """);
            await CreatePostgresVisitTableAsync(db, "AfterVisitSummaries", """
                "AuthorName" text NOT NULL,
                "Body" text NOT NULL,
                "CreatedAt" timestamp without time zone NOT NULL
                """);
            await CreatePostgresVisitTableAsync(db, "ReferralOrders", """
                "AuthorName" text NOT NULL,
                "Specialty" text NOT NULL,
                "ClinicianName" text NULL,
                "Reason" text NOT NULL,
                "CreatedAt" timestamp without time zone NOT NULL
                """);
            await CreatePostgresVisitTableAsync(db, "MedicalTranscripts", """
                "DoctorName" text NOT NULL,
                "VideoVisitId" integer NULL,
                "Body" text NOT NULL,
                "Status" text NOT NULL,
                "PatientCanView" boolean NOT NULL DEFAULT TRUE,
                "CreatedAt" timestamp without time zone NOT NULL,
                "UpdatedAt" timestamp without time zone NOT NULL,
                "EmailedAt" timestamp without time zone NULL
                """);
        }

        await db.Database.ExecuteSqlRawAsync(
            """CREATE INDEX IF NOT EXISTS "IX_ClinicalNotes_PatientUserId_CreatedAt" ON "ClinicalNotes" ("PatientUserId", "CreatedAt");""");
        await db.Database.ExecuteSqlRawAsync(
            """CREATE INDEX IF NOT EXISTS "IX_VisitMessages_PatientUserId_DoctorUserId_SentAt" ON "VisitMessages" ("PatientUserId", "DoctorUserId", "SentAt");""");
        await db.Database.ExecuteSqlRawAsync(
            """CREATE INDEX IF NOT EXISTS "IX_VideoVisits_PatientUserId_DoctorUserId_CreatedAt" ON "VideoVisits" ("PatientUserId", "DoctorUserId", "CreatedAt");""");
        await db.Database.ExecuteSqlRawAsync(
            """CREATE INDEX IF NOT EXISTS "IX_AfterVisitSummaries_PatientUserId_CreatedAt" ON "AfterVisitSummaries" ("PatientUserId", "CreatedAt");""");
        await db.Database.ExecuteSqlRawAsync(
            """CREATE INDEX IF NOT EXISTS "IX_ReferralOrders_PatientUserId_CreatedAt" ON "ReferralOrders" ("PatientUserId", "CreatedAt");""");
        await db.Database.ExecuteSqlRawAsync(
            """CREATE INDEX IF NOT EXISTS "IX_MedicalTranscripts_PatientUserId_DoctorUserId_CreatedAt" ON "MedicalTranscripts" ("PatientUserId", "DoctorUserId", "CreatedAt");""");
        await EnsureVisitDetailColumnsAsync(db);
    }

    private static async Task EnsureVisitDetailColumnsAsync(ApplicationDbContext db)
    {
        if (db.Database.IsSqlite())
        {
            var connection = db.Database.GetDbConnection();
            var wasOpen = connection.State == System.Data.ConnectionState.Open;
            if (!wasOpen)
                await connection.OpenAsync();

            try
            {
                var notes = await ReadSqliteColumnsAsync(connection, "ClinicalNotes");
                await TryAddColumnAsync(db, notes, "Section",
                    """ALTER TABLE "ClinicalNotes" ADD COLUMN "Section" TEXT NOT NULL DEFAULT 'Doctor'""");
                await TryAddColumnAsync(db, notes, "AuthorUserId",
                    """ALTER TABLE "ClinicalNotes" ADD COLUMN "AuthorUserId" TEXT NOT NULL DEFAULT ''""");
                await TryAddColumnAsync(db, notes, "AuthorRole",
                    """ALTER TABLE "ClinicalNotes" ADD COLUMN "AuthorRole" TEXT NOT NULL DEFAULT 'Doctor'""");
                var visits = await ReadSqliteColumnsAsync(connection, "VideoVisits");
                await TryAddColumnAsync(db, visits, "Specialty",
                    """ALTER TABLE "VideoVisits" ADD COLUMN "Specialty" TEXT NULL""");
            }
            finally
            {
                if (!wasOpen)
                    await connection.CloseAsync();
            }
        }
        else
        {
            await db.Database.ExecuteSqlRawAsync(
                """ALTER TABLE "ClinicalNotes" ADD COLUMN IF NOT EXISTS "Section" text NOT NULL DEFAULT 'Doctor';""");
            await db.Database.ExecuteSqlRawAsync(
                """ALTER TABLE "ClinicalNotes" ADD COLUMN IF NOT EXISTS "AuthorUserId" text NOT NULL DEFAULT '';""");
            await db.Database.ExecuteSqlRawAsync(
                """ALTER TABLE "ClinicalNotes" ADD COLUMN IF NOT EXISTS "AuthorRole" text NOT NULL DEFAULT 'Doctor';""");
            await db.Database.ExecuteSqlRawAsync(
                """ALTER TABLE "VideoVisits" ADD COLUMN IF NOT EXISTS "Specialty" text NULL;""");
        }

        await db.Database.ExecuteSqlRawAsync(
            """UPDATE "ClinicalNotes" SET "AuthorUserId" = "DoctorUserId" WHERE "AuthorUserId" IS NULL OR "AuthorUserId" = '';""");
        await db.Database.ExecuteSqlRawAsync(
            """UPDATE "ClinicalNotes" SET "Section" = 'Doctor' WHERE "Section" IS NULL OR "Section" = '';""");
        await db.Database.ExecuteSqlRawAsync(
            """UPDATE "ClinicalNotes" SET "AuthorRole" = 'Doctor' WHERE "AuthorRole" IS NULL OR "AuthorRole" = '';""");
    }

    private static Task CreateSqliteVisitTableAsync(ApplicationDbContext db, string name, string extraColumns)
    {
        var sql = """
            CREATE TABLE IF NOT EXISTS "
            """ + name + """
            " (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_
            """ + name + """
            " PRIMARY KEY AUTOINCREMENT,
                "PatientUserId" TEXT NOT NULL,
                "DoctorUserId" TEXT NOT NULL,
            """ + extraColumns + """
            ,
                CONSTRAINT "FK_
            """ + name + """
            _AspNetUsers_PatientUserId" FOREIGN KEY ("PatientUserId") REFERENCES "AspNetUsers" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_
            """ + name + """
            _AspNetUsers_DoctorUserId" FOREIGN KEY ("DoctorUserId") REFERENCES "AspNetUsers" ("Id") ON DELETE RESTRICT
            );
            """;
        return db.Database.ExecuteSqlRawAsync(sql);
    }

    private static Task CreatePostgresVisitTableAsync(ApplicationDbContext db, string name, string extraColumns)
    {
        var sql = """
            CREATE TABLE IF NOT EXISTS "
            """ + name + """
            " (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "PatientUserId" text NOT NULL,
                "DoctorUserId" text NOT NULL,
            """ + extraColumns + """
            ,
                CONSTRAINT "FK_
            """ + name + """
            _AspNetUsers_PatientUserId" FOREIGN KEY ("PatientUserId") REFERENCES "AspNetUsers" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_
            """ + name + """
            _AspNetUsers_DoctorUserId" FOREIGN KEY ("DoctorUserId") REFERENCES "AspNetUsers" ("Id") ON DELETE RESTRICT
            );
            """;
        return db.Database.ExecuteSqlRawAsync(sql);
    }

    private static async Task EnsureMedicationHistorySchemaAsync(ApplicationDbContext db)
    {
        if (db.Database.IsSqlite())
        {
            var connection = db.Database.GetDbConnection();
            var wasOpen = connection.State == System.Data.ConnectionState.Open;
            if (!wasOpen)
                await connection.OpenAsync();

            try
            {
                var columns = await ReadSqliteColumnsAsync(connection, "Medications");
                await TryAddColumnAsync(db, columns, "PrescribingDoctorUserId",
                    """ALTER TABLE "Medications" ADD COLUMN "PrescribingDoctorUserId" TEXT NULL""");
            }
            finally
            {
                if (!wasOpen)
                    await connection.CloseAsync();
            }

            await db.Database.ExecuteSqlRawAsync(
                """
                CREATE TABLE IF NOT EXISTS "MedicationChanges" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_MedicationChanges" PRIMARY KEY AUTOINCREMENT,
                    "MedicationId" INTEGER NOT NULL,
                    "PatientUserId" TEXT NOT NULL,
                    "ActorUserId" TEXT NULL,
                    "ActorName" TEXT NOT NULL,
                    "Summary" TEXT NOT NULL,
                    "ChangedAt" TEXT NOT NULL,
                    CONSTRAINT "FK_MedicationChanges_Medications_MedicationId" FOREIGN KEY ("MedicationId") REFERENCES "Medications" ("Id") ON DELETE CASCADE
                );
                """);
        }
        else
        {
            await db.Database.ExecuteSqlRawAsync(
                """ALTER TABLE "Medications" ADD COLUMN IF NOT EXISTS "PrescribingDoctorUserId" text NULL;""");
            await db.Database.ExecuteSqlRawAsync(
                """
                CREATE TABLE IF NOT EXISTS "MedicationChanges" (
                    "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                    "MedicationId" integer NOT NULL,
                    "PatientUserId" text NOT NULL,
                    "ActorUserId" text NULL,
                    "ActorName" text NOT NULL,
                    "Summary" text NOT NULL,
                    "ChangedAt" timestamp without time zone NOT NULL,
                    CONSTRAINT "FK_MedicationChanges_Medications_MedicationId" FOREIGN KEY ("MedicationId") REFERENCES "Medications" ("Id") ON DELETE CASCADE
                );
                """);
        }

        await db.Database.ExecuteSqlRawAsync(
            """CREATE INDEX IF NOT EXISTS "IX_MedicationChanges_MedicationId_ChangedAt" ON "MedicationChanges" ("MedicationId", "ChangedAt");""");
        await db.Database.ExecuteSqlRawAsync(
            """CREATE INDEX IF NOT EXISTS "IX_MedicationChanges_PatientUserId_ChangedAt" ON "MedicationChanges" ("PatientUserId", "ChangedAt");""");
    }

    private static async Task TryAddColumnAsync(
        ApplicationDbContext db,
        HashSet<string> columns,
        string name,
        string alterSql)
    {
        if (columns.Contains(name))
            return;

        try
        {
            await db.Database.ExecuteSqlRawAsync(alterSql);
            columns.Add(name);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 1)
        {
            // Column already exists (schema drift / concurrent migration).
        }
    }
}
