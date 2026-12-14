using Microsoft.EntityFrameworkCore;
using Sds.Api.Domain;

namespace Sds.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Faculty> Faculties => Set<Faculty>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<User> Users => Set<User>();
    public DbSet<PasswordResetRequest> PasswordResetRequests => Set<PasswordResetRequest>();
    public DbSet<Course> Courses => Set<Course>();
    public DbSet<LearningOutcome> LearningOutcomes => Set<LearningOutcome>();
    public DbSet<ProgramOutcome> ProgramOutcomes => Set<ProgramOutcome>();
    public DbSet<Exam> Exams => Set<Exam>();
    public DbSet<ExamDocument> ExamDocuments => Set<ExamDocument>();
    public DbSet<ExamQuestion> ExamQuestions => Set<ExamQuestion>();
    public DbSet<AnswerKey> AnswerKeys => Set<AnswerKey>();
    public DbSet<ExamStudent> ExamStudents => Set<ExamStudent>();
    public DbSet<ExamComponent> ExamComponents => Set<ExamComponent>();
    public DbSet<ComponentScore> ComponentScores => Set<ComponentScore>();
    public DbSet<QuestionScore> QuestionScores => Set<QuestionScore>();
    public DbSet<QuestionOutcome> QuestionOutcomes => Set<QuestionOutcome>();
    public DbSet<GradingSettings> GradingSettings => Set<GradingSettings>();
    public DbSet<CourseAssistant> CourseAssistants => Set<CourseAssistant>();
    public DbSet<ImprovementMeasure> ImprovementMeasures => Set<ImprovementMeasure>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<RequestLog> RequestLogs => Set<RequestLog>();
    public DbSet<BolognaFetch> BolognaFetches => Set<BolognaFetch>();
    public DbSet<AiQuestionSuggestion> AiQuestionSuggestions => Set<AiQuestionSuggestion>();
    public DbSet<OpticFormSettings> OpticFormSettings => Set<OpticFormSettings>();
    public DbSet<OpticChangeRequest> OpticChangeRequests => Set<OpticChangeRequest>();
    public DbSet<AcademicTerm> AcademicTerms => Set<AcademicTerm>();
    public DbSet<AnalysisRequest> AnalysisRequests => Set<AnalysisRequest>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Faculty>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(10);
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasIndex(x => x.Code).IsUnique();
        });

        b.Entity<Department>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(10);
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasIndex(x => new { x.FacultyId, x.Code }).IsUnique();
        });

        b.Entity<User>(e =>
        {
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.Email).HasMaxLength(200);
            e.Property(x => x.FullName).HasMaxLength(200);
            e.HasOne(x => x.Faculty).WithMany().HasForeignKey(x => x.FacultyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<PasswordResetRequest>(e =>
        {
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.ResolvedBy).WithMany().HasForeignKey(x => x.ResolvedById).OnDelete(DeleteBehavior.NoAction);
        });


        b.Entity<OpticChangeRequest>(e =>
        {
            e.HasOne(x => x.RequestedBy).WithMany().HasForeignKey(x => x.RequestedById).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.ResolvedBy).WithMany().HasForeignKey(x => x.ResolvedById).OnDelete(DeleteBehavior.NoAction);
        });

        b.Entity<Course>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.AcademicYear).HasMaxLength(9);
            e.HasOne(x => x.Instructor).WithMany(u => u.Courses).HasForeignKey(x => x.InstructorId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.CoInstructor).WithMany().HasForeignKey(x => x.CoInstructorId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
            // Çöpteki ders aynı dersin yeniden açılmasını engellemesin.
            e.HasIndex(x => new { x.Code, x.AcademicYear, x.InstructorId }).IsUnique().HasFilter("\"DeletedAt\" IS NULL");
            e.HasQueryFilter(x => x.DeletedAt == null);
            // Yazma yetkisi (AccessService.CanEdit) yardımcıları da sorar; ders hiçbir yerde onlarsız yüklenmesin.
            e.Navigation(x => x.Assistants).AutoInclude();
        });

        b.Entity<AcademicTerm>(e =>
        {
            e.Property(x => x.AcademicYear).HasMaxLength(9);
            e.HasIndex(x => new { x.AcademicYear, x.Season, x.FacultyId }).IsUnique();
        });

        b.Entity<AnalysisRequest>(e =>
        {
            e.HasIndex(x => x.CourseId);
            e.Property(x => x.RequestedByName).HasMaxLength(200);
            e.Property(x => x.Note).HasMaxLength(1000);
        });

        b.Entity<BolognaFetch>().HasIndex(x => new { x.UserId, x.At });
        b.Entity<RequestLog>().HasIndex(x => x.At);
        b.Entity<AuditLog>(e =>
        {
            e.HasIndex(x => x.CourseId);
            e.HasIndex(x => x.DepartmentId);
            e.Property(x => x.UserName).HasMaxLength(200);
            e.Property(x => x.Action).HasMaxLength(100);
        });

        b.Entity<AiQuestionSuggestion>(e =>
        {
            e.HasOne<Exam>().WithMany().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.ExamId, x.Booklet, x.QuestionNo }).IsUnique();
            e.Property(x => x.Booklet).HasMaxLength(4);
            e.Property(x => x.Summary).HasMaxLength(500);
            e.Property(x => x.Model).HasMaxLength(100);
        });

        b.Entity<CourseAssistant>(e =>
        {
            e.HasOne(x => x.Course).WithMany(c => c.Assistants).HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.CourseId, x.UserId }).IsUnique();
        });

        b.Entity<Exam>(e =>
        {
            e.Property(x => x.MaxScore).HasPrecision(6, 2);
            e.HasQueryFilter(x => x.DeletedAt == null);
        });
        b.Entity<ImprovementMeasure>(e =>
        {
            e.Property(x => x.Text).HasMaxLength(600);
            e.Property(x => x.CreatedBy).HasMaxLength(200);
            e.HasOne(x => x.Exam).WithMany().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ExamDocument>(e =>
        {
            e.HasKey(x => new { x.ExamId, x.Booklet });
            e.Property(x => x.Booklet).HasMaxLength(2);
            e.HasOne(x => x.Exam).WithMany().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.FileName).HasMaxLength(260);
            e.Property(x => x.ContentType).HasMaxLength(100);
        });
        b.Entity<ExamQuestion>(e =>
        {
            e.Property(x => x.Points).HasPrecision(6, 2);
            e.Property(x => x.Booklet).HasMaxLength(2);
            e.HasIndex(x => new { x.ExamId, x.Booklet, x.No }).IsUnique();
        });
        b.Entity<Exam>().Navigation(x => x.Components).AutoInclude();
        b.Entity<ExamComponent>(e => e.Property(x => x.Name).HasMaxLength(100));
        b.Entity<ComponentScore>(e =>
        {
            e.Property(x => x.Score).HasPrecision(6, 2);
            // Sınavdan iki silme yolu (öğrenci, ek not) olmasın: ek not silinirken notları serviste silinir.
            e.HasOne(x => x.ExamComponent).WithMany().HasForeignKey(x => x.ExamComponentId).OnDelete(DeleteBehavior.NoAction);
            e.HasIndex(x => new { x.ExamComponentId, x.ExamStudentId }).IsUnique();
        });
        b.Entity<AnswerKey>(e =>
        {
            e.Property(x => x.Booklet).HasMaxLength(2);
            e.HasIndex(x => new { x.ExamId, x.Booklet }).IsUnique();
        });

        b.Entity<ExamStudent>(e =>
        {
            e.Property(x => x.StudentNo).HasMaxLength(20);
            e.Property(x => x.FullName).HasMaxLength(200);
            e.Property(x => x.Booklet).HasMaxLength(2);
            e.Property(x => x.RawScore).HasPrecision(6, 2);
            e.Navigation(x => x.ComponentScores).AutoInclude(); // FinalScore her yüklemede ek notlara bakar
            e.Property(x => x.Bonus).HasPrecision(6, 2);
            e.Property(x => x.AdjustedScore).HasPrecision(6, 2);
            e.Ignore(x => x.ExamScore);
            e.Ignore(x => x.FinalScore);
            e.Ignore(x => x.Attended);
            e.HasIndex(x => new { x.ExamId, x.StudentNo });
        });

        b.Entity<QuestionScore>(e =>
        {
            e.Property(x => x.Score).HasPrecision(6, 2);
            e.HasIndex(x => new { x.ExamStudentId, x.QuestionNo }).IsUnique();
        });

        b.Entity<ProgramOutcome>(e => e.HasIndex(x => new { x.DepartmentId, x.No }).IsUnique());

        b.Entity<QuestionOutcome>(e =>
        {
            e.Property(x => x.Booklet).HasMaxLength(2);
            e.HasKey(x => new { x.ExamId, x.Booklet, x.QuestionNo, x.LearningOutcomeId });
            // Ders silinince çıktılar ve sınavlar zaten silinir; çift kaskad yolunu kır.
            e.HasOne(x => x.LearningOutcome).WithMany().HasForeignKey(x => x.LearningOutcomeId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}
