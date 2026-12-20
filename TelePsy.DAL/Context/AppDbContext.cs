using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using TelePsy.Domain.Entities;

namespace TelePsy.DAL.Context
{
    public class AppDbContext : IdentityDbContext<User>
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
        {
        }

        public DbSet<Person> People { get; set; }
        public DbSet<Patient> Patients { get; set; }
        public DbSet<Psychologist> Psychologists { get; set; }
        public DbSet<Admin> Admins { get; set; }
        public DbSet<Appointment> Appointments { get; set; }
        public DbSet<Payment> Payments { get; set; }
        public DbSet<PaymentAttempt> PaymentAttempts { get; set; }
        public DbSet<WompiWebhookLog> WompiWebhookLogs { get; set; }
        public DbSet<SessionPackage> SessionPackages { get; set; }
        public DbSet<ClinicalRecord> ClinicalRecords { get; set; }
        public DbSet<AuditLog> AuditLogs { get; set; }
        public DbSet<Invoice> Invoices { get; set; }
        public DbSet<InvoiceDetail> InvoiceDetails { get; set; }
        public DbSet<GlobalConfiguration> GlobalConfigurations { get; set; }
        public DbSet<WorkSchedule> WorkSchedules { get; set; }
        public DbSet<BlockedSlot> BlockedSlots { get; set; }
        public DbSet<Therapy> Therapies { get; set; }
        public DbSet<PsychologistTherapy> PsychologistTherapies { get; set; }
        public DbSet<PsychologyNote> PsychologyNotes { get; set; }
        public DbSet<ServiceAttentionRecord> ServiceAttentionRecords { get; set; }
        public DbSet<Specialty> Specialties { get; set; }
        public DbSet<PsychologistSpecialty> PsychologistSpecialties { get; set; }
        public DbSet<Department> Departments { get; set; }
        public DbSet<City> Cities { get; set; }
        public DbSet<Review> Reviews { get; set; }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            // Configure relationships
            builder.Entity<Person>(entity =>
            {
                entity.HasOne(p => p.User)
                    .WithOne(u => u.Person)
                    .HasForeignKey<Person>(p => p.UserId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.Property(e => e.FirstName).IsRequired().HasMaxLength(100);
                entity.Property(e => e.LastName).IsRequired().HasMaxLength(100);
                entity.Property(e => e.Gender).HasMaxLength(20);
                entity.Property(e => e.City).HasMaxLength(100);
            });

            builder.Entity<Appointment>(entity =>
            {
                entity.HasOne(a => a.Patient)
                    .WithMany(p => p.Appointments)
                    .HasForeignKey(a => a.PatientId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(a => a.Psychologist)
                    .WithMany(p => p.Appointments)
                    .HasForeignKey(a => a.PsychologistId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.Property(e => e.Status).IsRequired().HasMaxLength(50);
            
                entity.HasOne(a => a.Payment)
                    .WithOne(p => p.Appointment)
                    .HasForeignKey<Payment>(p => p.AppointmentId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(a => a.SessionPackage)
                    .WithMany(sp => sp.Appointments)
                    .HasForeignKey(a => a.SessionPackageId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            builder.Entity<ClinicalRecord>(entity =>
            {
                entity.HasOne(c => c.Patient)
                    .WithMany(p => p.ClinicalRecords)
                    .HasForeignKey(c => c.PatientId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.Property(e => e.Diagnosis).IsRequired(); // Encrypted but required
            });

            builder.Entity<Patient>(entity =>
            {
                entity.HasOne(p => p.Person)
                    .WithMany()
                    .HasForeignKey(p => p.PersonId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.Property(e => e.Occupation).HasMaxLength(100);
            });

            builder.Entity<Psychologist>(entity =>
            {
                entity.HasOne(p => p.Person)
                    .WithMany()
                    .HasForeignKey(p => p.PersonId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.Property(e => e.LicenseNumber).IsRequired().HasMaxLength(50);
            });

            builder.Entity<WorkSchedule>(entity =>
            {
                entity.HasOne(ws => ws.Psychologist)
                    .WithMany(p => p.WorkSchedules)
                    .HasForeignKey(ws => ws.PsychologistId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            builder.Entity<Admin>(entity =>
            {
                entity.HasOne(a => a.Person)
                    .WithMany()
                    .HasForeignKey(a => a.PersonId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            builder.Entity<Invoice>(entity =>
            {
                entity.HasOne(i => i.Patient)
                    .WithMany()
                    .HasForeignKey(i => i.PatientId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(i => i.Psychologist)
                    .WithMany()
                    .HasForeignKey(i => i.PsychologistId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(i => i.ProcessedByUser)
                    .WithMany()
                    .HasForeignKey(i => i.ProcessedByUserId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.Property(i => i.ProcessedByName).HasMaxLength(200);
                entity.Property(i => i.PaymentAccountSnapshot).HasMaxLength(250);

                entity.HasOne(i => i.Payment)
                    .WithOne(p => p.PatientInvoice)
                    .HasForeignKey<
                        Payment>(p =>
                        p.PatientInvoiceId) // Configuring 1:1, Invoice is principal side? Payment depends on Invoice?
                    // Actually, if Payment exists first, and Invoice is created later...
                    // Let's rely on manual setting or standard FK.
                    // If Payment has PatientInvoiceId, then Payment -> Invoice is the FK relationship.
                    .OnDelete(DeleteBehavior.Restrict);
            });

            builder.Entity<InvoiceDetail>(entity =>
            {
                entity.HasOne(d => d.Invoice)
                    .WithMany(i => i.Details)
                    .HasForeignKey(d => d.InvoiceId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(d => d.Appointment)
                    .WithMany() // Appointment doesn't need to know about details directly
                    .HasForeignKey(d => d.AppointmentId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.Property(d => d.CommissionRate).HasColumnType("decimal(5,4)");
            });

            builder.Entity<PaymentAttempt>(entity =>
            {
                entity.HasOne(attempt => attempt.Payment)
                    .WithMany(payment => payment.Attempts)
                    .HasForeignKey(attempt => attempt.PaymentId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.Property(attempt => attempt.Provider).IsRequired().HasMaxLength(32);
                entity.Property(attempt => attempt.ProviderReference).IsRequired().HasMaxLength(255);
                entity.Property(attempt => attempt.GatewayTransactionId).HasMaxLength(255);
                entity.Property(attempt => attempt.Amount).HasColumnType("decimal(18,2)");
                entity.Property(attempt => attempt.Currency).IsRequired().HasMaxLength(3);
                entity.Property(attempt => attempt.Status).IsRequired().HasMaxLength(32);
                entity.HasIndex(attempt => new { attempt.Provider, attempt.ProviderReference })
                    .IsUnique()
                    .HasFilter("[Provider] = N'Wompi'");
            });

            builder.Entity<WompiWebhookLog>(entity =>
            {
                entity.Property(log => log.EventType).IsRequired().HasMaxLength(100);
                entity.Property(log => log.Environment).IsRequired().HasMaxLength(32);
                entity.Property(log => log.Reference).HasMaxLength(255);
                entity.Property(log => log.TransactionId).HasMaxLength(255);
                entity.Property(log => log.TransactionStatus).HasMaxLength(32);
                entity.Property(log => log.Currency).HasMaxLength(3);
                entity.Property(log => log.ProcessingStatus).IsRequired().HasMaxLength(32);
                entity.Property(log => log.ProcessingMessage).HasMaxLength(500);
                entity.HasIndex(log => log.ReceivedAt);
                entity.HasIndex(log => log.Reference);
            });

            // SessionPackage Configuration
            builder.Entity<SessionPackage>(entity =>
            {
                entity.HasOne(sp => sp.Patient)
                    .WithMany()
                    .HasForeignKey(sp => sp.PatientId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(sp => sp.Psychologist)
                    .WithMany()
                    .HasForeignKey(sp => sp.PsychologistId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(sp => sp.Therapy)
                    .WithMany()
                    .HasForeignKey(sp => sp.TherapyId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(sp => sp.Payment)
                    .WithOne()
                    .HasForeignKey<SessionPackage>(sp => sp.PaymentId)
                    .OnDelete(DeleteBehavior.Restrict);
                    
                entity.Property(sp => sp.OriginalTotalAmount).HasColumnType("decimal(18,2)");
                entity.Property(sp => sp.DiscountPercentage).HasColumnType("decimal(18,2)");
                entity.Property(sp => sp.FinalAmount).HasColumnType("decimal(18,2)");
            });

            // Therapy Configuration
            builder.Entity<Therapy>(entity =>
            {
                entity.Property(e => e.Name).IsRequired().HasMaxLength(100);
                entity.Property(e => e.Description).IsRequired().HasMaxLength(500);
            });

            // PsychologistTherapy Configuration
            builder.Entity<PsychologistTherapy>(entity =>
            {
                entity.HasOne(pt => pt.Psychologist)
                    .WithMany(p => p.Therapies)
                    .HasForeignKey(pt => pt.PsychologistId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(pt => pt.Therapy)
                    .WithMany(t => t.PsychologistTherapies)
                    .HasForeignKey(pt => pt.TherapyId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.Property(pt => pt.Rate).HasColumnType("decimal(18,2)");
            });

            // Appointment Therapy Relation
            builder.Entity<Appointment>(entity =>
            {
                entity.HasOne(a => a.Therapy)
                    .WithMany()
                    .HasForeignKey(a => a.TherapyId)
                    .OnDelete(DeleteBehavior.Restrict);

            });

            // Specialty Configurations
            builder.Entity<Specialty>(entity =>
            {
                entity.Property(e => e.Name).IsRequired().HasMaxLength(150);
                entity.Property(e => e.Description).HasMaxLength(500);
            });

            // PsychologistSpecialty Configuration
            builder.Entity<PsychologistSpecialty>(entity =>
            {
                entity.HasOne(ps => ps.Psychologist)
                    .WithMany(p => p.Specialties)
                    .HasForeignKey(ps => ps.PsychologistId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(ps => ps.Specialty)
                    .WithMany(s => s.PsychologistSpecialties)
                    .HasForeignKey(ps => ps.SpecialtyId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            // ServiceAttentionRecord Configuration
            builder.Entity<ServiceAttentionRecord>(entity =>
            {
                entity.HasOne(r => r.Patient)
                    .WithMany()
                    .HasForeignKey(r => r.PatientId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(r => r.Psychologist)
                    .WithMany()
                    .HasForeignKey(r => r.PsychologistId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(r => r.Therapy)
                    .WithMany()
                    .HasForeignKey(r => r.TherapyId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(r => r.InitialAppointment)
                    .WithMany()
                    .HasForeignKey(r => r.InitialAppointmentId)
                    .OnDelete(DeleteBehavior.SetNull);

                entity.HasMany(r => r.EvolutionNotes)
                    .WithOne(n => n.ServiceAttentionRecord)
                    .HasForeignKey(n => n.ServiceAttentionRecordId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            // Review Configuration
            builder.Entity<Review>(entity =>
            {
                entity.HasIndex(r => r.AppointmentId).IsUnique();
                entity.HasIndex(r => new { r.PsychologistId, r.CreatedAt });

                entity.Property(r => r.Rating).IsRequired();
                entity.Property(r => r.Comment).HasMaxLength(1000);
                entity.Property(r => r.IsAnonymous).HasDefaultValue(true);
                entity.Property(r => r.CreatedAt).IsRequired();

                entity.HasOne(r => r.Appointment)
                    .WithOne(a => a.Review)
                    .HasForeignKey<Review>(r => r.AppointmentId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(r => r.Patient)
                    .WithMany(p => p.Reviews)
                    .HasForeignKey(r => r.PatientId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(r => r.Psychologist)
                    .WithMany(p => p.Reviews)
                    .HasForeignKey(r => r.PsychologistId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            // Force UTC for all DateTime properties
            var dateTimeConverter = new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime, DateTime>(
                v => v.Kind == DateTimeKind.Utc ? v : v.ToUniversalTime(),
                v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

            foreach (var entityType in builder.Model.GetEntityTypes())
            {
                foreach (var property in entityType.GetProperties())
                {
                    if (property.ClrType == typeof(DateTime) || property.ClrType == typeof(DateTime?))
                    {
                        property.SetValueConverter(dateTimeConverter);
                    }
                }
            }
        }
    }
}
