using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using ClosedXML.Excel;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Sds.Api.Data;
using Sds.Api.Domain;
using Sds.Api.Dtos;
using Sds.Api.Services;

namespace Sds.Tests;

/// <summary>
/// Servis katmanını bellek içi SQLite üzerinde çalıştırır. Kurulum:
/// F1 (D1, D2) ve F2 (D3) fakülteleri; dekan F1, bölüm başkanı D1, öğretim elemanları I1 (D1), I2 (D2), I3 (D3); her birine bir ders.
/// </summary>
public sealed class ServiceTests : IDisposable
{
    readonly SqliteConnection conn = new("DataSource=:memory:");
    readonly Dictionary<string, User> users = new();
    readonly Dictionary<string, Course> courses = new();
    const string Password = "Gizli123*";
    readonly FakeMail mail = new();
    readonly FakeExamAi ai = new();

    /// <summary>Gönderilen e-postaları toplar; testler geçici şifreyi ve sıfırlama bağlantısını buradan okur.</summary>
    sealed class FakeMail() : MailService(new ConfigurationBuilder().Build(), Microsoft.Extensions.Logging.Abstractions.NullLogger<MailService>.Instance)
    {
        public readonly List<(string To, string Body)> Sent = new();
        public override Task SendAsync(string to, string subject, string body) { Sent.Add((to, body)); return Task.CompletedTask; }
    }

    public ServiceTests()
    {
        conn.Open();
        using var db = NewDb();
        db.Database.EnsureCreated();
        db.GradingSettings.Add(new GradingSettings());
        Seeder.SeedOpticTemplatesAsync(db).GetAwaiter().GetResult();
        var f1 = new Faculty { Code = "33", Name = "F1" };
        var f2 = new Faculty { Code = "34", Name = "F2" };
        var d1 = new Department { Code = "01", Name = "D1", Faculty = f1 };
        var d2 = new Department { Code = "02", Name = "D2", Faculty = f1 };
        var d3 = new Department { Code = "01", Name = "D3", Faculty = f2 };
        db.AddRange(f1, f2, d1, d2, d3);
        db.SaveChanges();

        User U(string key, UserRole role, Faculty? f, Department? d)
        {
            var u = new User { Email = $"{key}@x.edu.tr", FullName = key, Role = role, FacultyId = f?.Id ?? d?.FacultyId, DepartmentId = d?.Id };
            u.PasswordHash = AuthService.Hash(u, Password);
            db.Users.Add(u);
            return users[key] = u;
        }
        U("admin", UserRole.Admin, null, null);
        U("dean1", UserRole.Dean, f1, null);
        U("head1", UserRole.DepartmentHead, null, d1);
        U("i1", UserRole.Instructor, null, d1);
        U("i2", UserRole.Instructor, null, d2);
        U("i3", UserRole.Instructor, null, d3);
        db.SaveChanges();

        foreach (var (key, dept) in new[] { ("i1", d1), ("i2", d2), ("i3", d3) })
        {
            var c = new Course { Code = "330" + key, Name = "Ders " + key, AcademicYear = "2026-2027", DepartmentId = dept.Id, InstructorId = users[key].Id };
            c.Outcomes.Add(new LearningOutcome { OrderNo = 1, Description = "ÖÇ1" });
            c.Outcomes.Add(new LearningOutcome { OrderNo = 2, Description = "ÖÇ2" });
            db.Courses.Add(c);
            courses[key] = c;
        }
        db.SaveChanges();
    }

    public void Dispose() => conn.Dispose();

    AppDbContext NewDb() => new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options);

    /// <summary>Verilen kullanıcı adına (ya da anonim) servis örnekleri.</summary>
    (AppDbContext Db, AccessService Access, CourseService Courses, ExamService Exams, AccountService Accounts, AdminService Admin, AuditService Audit, TermService Terms) As(string? key, UserRole? panel = null, string? token = null)
    {
        var db = NewDb();
        var claims = token is not null ? new JwtSecurityTokenHandler().ReadJwtToken(token).Claims.ToList() // gerçek belirteçteki talepler
            : key is null ? [] : new List<Claim> { new(ClaimTypes.NameIdentifier, users[key].Id.ToString()) };
        if (panel is { } r) claims.Add(new Claim(ClaimTypes.Role, r.ToString())); // belirteçteki aktif panel
        var principal = key is null && token is null
            ? new ClaimsPrincipal(new ClaimsIdentity())
            : new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
        var access = new AccessService(db, new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = principal } });
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:Key"] = "test-anahtari-en-az-otuz-iki-karakter-uzunlugunda", ["Jwt:Issuer"] = "test",
        }).Build();
        var audit = new AuditService(db, access);
        var terms = new TermService(db, access, audit);
        return (db, access, new CourseService(db, access, audit, terms), new ExamService(db, access, audit, ai, terms), new AccountService(db, new AuthService(config), access, mail, audit),
            new AdminService(db, access, mail, audit), audit, terms);
    }

    [Theory]
    [InlineData("i1", new[] { "i1" })]
    [InlineData("head1", new[] { "i1" })]
    [InlineData("dean1", new[] { "i1", "i2" })]
    [InlineData("admin", new[] { "i1", "i2", "i3" })]
    public async Task Course_visibility_follows_role_scope(string who, string[] expected)
    {
        var s = As(who);
        var list = await s.Courses.ListAsync(null);
        Assert.Equal(expected.Select(k => courses[k].Id).OrderBy(x => x), list.Select(c => c.Id).OrderBy(x => x));
        Assert.All(list, c => Assert.Equal(who == "i1", c.CanEdit));
    }

    [Fact]
    public async Task Outcome_add_and_delete_are_audited()
    {
        var i1 = As("i1");
        var o = await i1.Courses.AddOutcomeAsync(courses["i1"].Id, new CreateOutcomeRequest("Test çıktısı"));
        await i1.Courses.DeleteOutcomeAsync(courses["i1"].Id, o.Id);
        using var db = NewDb();
        Assert.Equal("Test çıktısı", db.AuditLogs.Single(a => a.Action == "Öğrenme çıktısı eklendi").NewValue);
        Assert.Equal("Test çıktısı", db.AuditLogs.Single(a => a.Action == "Öğrenme çıktısı silindi").OldValue);
    }

    [Theory]
    [InlineData("head1")]
    [InlineData("dean1")]
    [InlineData("admin")]
    public async Task Read_only_roles_cannot_change_course_data(string who)
    {
        var s = As(who);
        var ex = await Assert.ThrowsAsync<AppException>(() => s.Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Midterm, ExamFormat.MultipleChoice)));
        Assert.Equal(StatusCodes.Status403Forbidden, ex.Status);
        ex = await Assert.ThrowsAsync<AppException>(() => s.Courses.AddOutcomeAsync(courses["i1"].Id, new CreateOutcomeRequest("x")));
        Assert.Equal(StatusCodes.Status403Forbidden, ex.Status);
        ex = await Assert.ThrowsAsync<AppException>(() => s.Courses.CreateAsync(new CreateCourseRequest("3301999", "X", "2026-2027")));
        Assert.Equal(StatusCodes.Status403Forbidden, ex.Status);
    }

    [Fact]
    public async Task Instructor_cannot_see_other_instructors_course_and_creates_course_in_own_department()
    {
        var s = As("i1");
        var ex = await Assert.ThrowsAsync<AppException>(() => s.Courses.GetAsync(courses["i2"].Id));
        Assert.Equal(StatusCodes.Status404NotFound, ex.Status);

        var c = await s.Courses.CreateAsync(new CreateCourseRequest("3301651", "YAPAY ZEKA", "2026-2027"));
        Assert.Equal(users["i1"].DepartmentId, c.DepartmentId);
        Assert.True(c.CanEdit);
        await Assert.ThrowsAsync<AppException>(() => s.Courses.CreateAsync(new CreateCourseRequest("3301651", "YAPAY ZEKA", "2026-2027")));
    }

    [Fact]
    public async Task New_course_is_active_without_approval_passive_needs_a_reason_and_head_can_reassign()
    {
        var c = await As("i1").Courses.CreateAsync(new CreateCourseRequest("3301653", "GÖRÜNTÜ İŞLEME", "2026-2027"));
        Assert.True(c.Active); // onay talebi yok
        var exam = new CreateExamRequest(ExamType.Midterm, ExamFormat.MultipleChoice);

        // Pasife çekme: gerekçe zorunlu; başka bölümün hocası yapamaz; pasif derse sınav girilmez ve genel bakışa girmez.
        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() => As("i1").Courses.SetActiveAsync(c.Id, new SetCourseActiveRequest(false, " ")))).Status);
        await Assert.ThrowsAsync<AppException>(() => As("i2").Courses.SetActiveAsync(c.Id, new SetCourseActiveRequest(false, "x")));
        await As("i1").Courses.SetActiveAsync(c.Id, new SetCourseActiveRequest(false, "Bu dönem açılmadı"));
        await Assert.ThrowsAsync<AppException>(() => As("i1").Courses.CreateExamAsync(c.Id, exam));
        Assert.DoesNotContain((await new OverviewService(As("dean1").Db, As("dean1").Access, As("dean1").Terms).GetAsync("2026-2027", null)).Courses, x => x.Id == c.Id);
        Assert.Contains(await As("head1").Audit.ListAsync(null), a => a.Action == "Ders pasife alındı" && a.Reason == "Bu dönem açılmadı" && a.UserName == "i1");
        // Bölüm başkanı da gerekçeyle aktife alır.
        await As("head1").Courses.SetActiveAsync(c.Id, new SetCourseActiveRequest(true, "Ders açıldı"));
        await As("i1").Courses.CreateExamAsync(c.Id, exam);

        // Başka bölümün hocasına atanamaz; aynı bölümden yeni hocaya atanır ve ders onun olur.
        await Assert.ThrowsAsync<AppException>(() => As("head1").Courses.AssignInstructorAsync(c.Id, new AssignInstructorRequest(users["i2"].Id)));
        using (var db = NewDb())
        {
            var u = new User { Email = "i4@x.edu.tr", FullName = "i4", Role = UserRole.Instructor, FacultyId = users["i1"].FacultyId, DepartmentId = users["i1"].DepartmentId };
            u.PasswordHash = AuthService.Hash(u, Password);
            db.Users.Add(u);
            db.SaveChanges();
            users["i4"] = u;
        }
        Assert.Contains(await As("head1").Courses.InstructorsAsync(), x => x.Id == users["i4"].Id);
        await As("head1").Courses.AssignInstructorAsync(c.Id, new AssignInstructorRequest(users["i4"].Id));
        Assert.True((await As("i4").Courses.GetAsync(c.Id)).Course.CanEdit);
    }

    [Fact]
    public async Task Research_assistant_becomes_responsible_only_when_head_or_course_instructor_picks_them()
    {
        User Ra(string key, string title = "Arş. Gör.")
        {
            using var db = NewDb();
            var u = new User { Email = $"{key}@x.edu.tr", FullName = $"{title} {key}", Role = UserRole.Instructor, FacultyId = users["i1"].FacultyId, DepartmentId = users["i1"].DepartmentId };
            u.PasswordHash = AuthService.Hash(u, Password);
            db.Users.Add(u);
            db.SaveChanges();
            return users[key] = u;
        }
        var ra = Ra("ra1");
        var ra2 = Ra("ra2");
        var prof = Ra("prof1", "Doç. Dr.");
        var course = courses["i1"].Id;
        async Task<int> Status(Func<Task> act) => (await Assert.ThrowsAsync<AppException>(act)).Status;

        // Kendisi ders açamaz (otomatik sorumlu olmaz).
        Assert.Equal(403, await Status(() => As("ra1").Courses.CreateAsync(new CreateCourseRequest("9999", "DERS", CourseService.CurrentAcademicYear()))));

        // Dersin hocası: yardımcısını ikinci sorumlu yapar ve geri alır; araştırma görevlisi olmayanı seçemez, bölüm başkanının atadığını kaldıramaz.
        await As("i1").Courses.AddAssistantAsync(course, new AddAssistantRequest(ra.Id, "klasik okuma"));
        Assert.Equal(403, await Status(() => As("i1").Courses.AssignCoInstructorAsync(course, new AssignCoInstructorRequest(prof.Id)))); // aynı bölümün öğretim üyesi
        Assert.Equal(404, await Status(() => As("i2").Courses.AssignCoInstructorAsync(course, new AssignCoInstructorRequest(ra.Id)))); // başka dersin hocası dersi görmez
        await As("i1").Courses.AssignCoInstructorAsync(course, new AssignCoInstructorRequest(ra.Id));
        var led = (await As("ra1").Courses.GetAsync(course)).Course;
        Assert.True(led.CanEdit);
        Assert.Equal(ra.Id, led.CoInstructorId);
        Assert.Empty(await As("i1").Courses.AssistantsAsync(course)); // sorumlu olan artık yardımcı değil
        Assert.Contains(await As("i1").Audit.ListAsync(course), a => a.Action == "İkinci öğretim elemanı atandı" && a.NewValue == "Arş. Gör. ra1" && a.UserName == "i1");
        await As("i1").Courses.AssignCoInstructorAsync(course, new AssignCoInstructorRequest(null));
        Assert.Equal(404, await Status(() => As("ra1").Courses.GetAsync(course)));
        Assert.Contains(await As("i1").Audit.ListAsync(course), a => a.Action == "İkinci öğretim elemanı kaldırıldı" && a.OldValue == "Arş. Gör. ra1");

        // Bölüm başkanı: araştırma görevlisini listeden seçip dersin sorumlusu yapar.
        Assert.Contains(await As("head1").Courses.InstructorsAsync(), x => x.Id == ra2.Id);
        await As("head1").Courses.AssignInstructorAsync(course, new AssignInstructorRequest(ra2.Id));
        Assert.True((await As("ra2").Courses.GetAsync(course)).Course.IsResponsible);

        // Elle seçilen araştırma görevlisi yeni yıla Bologna aktarımıyla otomatik geçmez (Bologna onu yazmıyorsa).
        string code, next;
        using (var db = NewDb())
        {
            var c = db.Courses.Single(x => x.Id == course);
            (code, next) = (c.Code, $"{int.Parse(c.AcademicYear[..4]) + 1}-{int.Parse(c.AcademicYear[..4]) + 2}");
        }
        var fake = new FakeBologna
        {
            Programs = [new("y", "D1", "F1", "Lisans")],
            Courses = [new(code, "DERS", 1, 5, false, "d1")],
            Details = { ["d1"] = new(3, 0, 5, ["ÖÇ1"], Teachers: ["PROF. DR. KİMSE YOK"]) },
        };
        Assert.Equal(1, (await Bologna("head1", fake).ImportAsync(new BolognaImportRequest(next, [code], "Yeni yıl"))).Created);
        using var check = NewDb();
        Assert.Null(check.Courses.Single(x => x.Code == code && x.AcademicYear == next).InstructorId);
    }

    [Fact]
    public async Task Assistant_can_be_assigned_does_exam_work_but_not_course_settings_and_can_be_removed()
    {
        using (var db = NewDb())
        {
            var u = new User { Email = "a1@x.edu.tr", FullName = "Arş. Gör. a1", Role = UserRole.Instructor, FacultyId = users["i1"].FacultyId, DepartmentId = users["i1"].DepartmentId };
            u.PasswordHash = AuthService.Hash(u, Password);
            db.Users.Add(u);
            db.SaveChanges();
            users["a1"] = u;
        }
        var course = courses["i1"].Id;
        async Task<int> Status(Func<Task> act) => (await Assert.ThrowsAsync<AppException>(act)).Status;

        // Aday: yalnız dersin bölümünden; başka bölümün hocası atanamaz.
        var candidates = await As("i1").Courses.AssistantCandidatesAsync(course);
        Assert.Contains(candidates, x => x.Id == users["a1"].Id);
        Assert.DoesNotContain(candidates, x => x.Id == users["i2"].Id || x.Id == users["i1"].Id);
        // Yardımcı olarak yalnız araştırma görevlisi seçilebilir (öğretim üyesi seçilemez).
        Assert.Equal(400, await Status(() => As("i1").Courses.AddAssistantAsync(course, new AddAssistantRequest(users["i3"].Id))));
        Assert.Equal(400, await Status(() => As("i1").Courses.AddAssistantAsync(course, new AddAssistantRequest(users["i2"].Id))));
        Assert.Equal(404, await Status(() => As("a1").Courses.GetAsync(course))); // atanmadan ders görünmez
        Assert.Equal(403, await Status(() => As("head1").Courses.AddAssistantAsync(course, new AddAssistantRequest(users["a1"].Id)))); // yalnız sorumlu atar

        // Onay talebi yok: hoca doğrudan atar, işlem kaydına yazılır, bölüm başkanı listede görür.
        Assert.Equal(400, await Status(() => As("i1").Courses.AddAssistantAsync(course, new AddAssistantRequest(users["a1"].Id, "  ")))); // gerekçe zorunlu
        var list = await As("i1").Courses.AddAssistantAsync(course, new AddAssistantRequest(users["a1"].Id, "laboratuvar"));
        Assert.Equal("Arş. Gör. a1", Assert.Single(list).FullName);
        Assert.Equal("Arş. Gör. a1", Assert.Single(await As("head1").Courses.AssistantBoardAsync()).FullName);
        Assert.Contains(await As("i1").Audit.ListAsync(course), a => a.Action == "Yardımcı atandı" && a.Subject == "Arş. Gör. a1" && a.UserName == "i1" && a.Reason == "laboratuvar");

        // Yardımcı: dersi görür, sınav açar ve yükler; ama yardımcı atayamaz, çıktı ekleyemez, dersi silemez.
        var detail = await As("a1").Courses.GetAsync(course);
        Assert.True(detail.Course.CanEdit);
        Assert.False(detail.Course.IsResponsible);
        Assert.Contains(await As("a1").Courses.ListAsync(null), c => c.Id == course);
        var exam = await As("a1").Courses.CreateExamAsync(course, new CreateExamRequest(ExamType.Midterm, ExamFormat.MultipleChoice));
        await As("a1").Exams.UploadAsync(exam.Id,
            new[] { new UploadedOptic("a.txt", Text($"{"CEVAP ANAHTARI",-24}AB\n{"ALI",-13}V{"233301001",-9} AB\n"), "A") },
            new[] { new UploadedFile("l.xlsx", ClassList(("233301001", "Ali"))) });
        Assert.Equal(100m, Assert.Single(await As("a1").Exams.StudentsAsync(exam.Id)).RawScore);
        Assert.Equal(403, await Status(() => As("a1").Courses.AddAssistantAsync(course, new AddAssistantRequest(users["i1"].Id))));
        Assert.Equal(403, await Status(() => As("a1").Courses.AddOutcomeAsync(course, new CreateOutcomeRequest("x"))));
        Assert.Equal(403, await Status(() => As("a1").Courses.DeleteAsync(course)));
        Assert.Equal(403, await Status(() => As("i1").Courses.DeleteAsync(course))); // sorumlu hoca da dersi silemez: bölüm başkanı kaldırır

        // Hoca yardımcıyı doğrudan kaldırır; bölüm başkanı da kaldırabilir.
        Assert.Empty(await As("i1").Courses.RemoveAssistantAsync(course, users["a1"].Id, "dönem bitti"));
        Assert.Equal(404, await Status(() => As("a1").Courses.GetAsync(course)));
        Assert.Contains(await As("i1").Audit.ListAsync(course), a => a.Action == "Yardımcı kaldırıldı" && a.Reason == "dönem bitti");
        await As("i1").Courses.AddAssistantAsync(course, new AddAssistantRequest(users["a1"].Id, "bir"));
        Assert.Empty(await As("head1").Courses.RemoveAssistantAsync(course, users["a1"].Id, "görev bitti"));
        Assert.Equal(404, await Status(() => As("a1").Courses.GetAsync(course)));
        // Sınav silmek gerekçe ister.
        Assert.Equal(400, await Status(() => As("i1").Exams.DeleteAsync(exam.Id, " ")));
        Assert.Equal(404, await Status(() => As("a1").Exams.StudentsAsync(exam.Id)));
    }

    [Fact]
    public async Task Admin_impersonates_with_reason_actions_are_logged_and_private_data_is_closed()
    {
        var admin = As("admin");
        Assert.Equal(400, await StatusOf(() => admin.Accounts.ImpersonateAsync(new ImpersonateRequest(users["i1"].Id, "kısa"))));
        Assert.Equal(400, await StatusOf(() => admin.Accounts.ImpersonateAsync(new ImpersonateRequest(users["admin"].Id, "Yönetici hesabına geçiş denemesi"))));
        Assert.Equal(403, await StatusOf(() => As("head1").Accounts.ImpersonateAsync(new ImpersonateRequest(users["i1"].Id, "Yetkisiz geçiş denemesi"))));

        var login = await admin.Accounts.ImpersonateAsync(new ImpersonateRequest(users["i1"].Id, "Hoca izinde, not düzeltmesi"));
        Assert.Equal((users["i1"].Id, "", users["admin"].FullName), (login.User.Id, login.User.Email, login.User.ImpersonatedBy));

        var imp = As(null, token: login.Token);
        Assert.Equal("", (await imp.Accounts.MeAsync()).Email); // kişisel bilgi gizli
        Assert.Equal(403, await StatusOf(() => imp.Accounts.ChangePasswordAsync(new ChangePasswordRequest(Password, "YeniSifre123*"))));
        Assert.Equal(403, await StatusOf(() => imp.Accounts.ImpersonateAsync(new ImpersonateRequest(users["i2"].Id, "Zincirleme geçiş denemesi"))));

        // Hocanın yetkisiyle düzenler; kayıt yöneticinin adına ve gerekçesiyle düşer.
        await imp.Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Final, ExamFormat.MultipleChoice));
        await imp.Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Final, ExamFormat.MultipleChoice, "Sınav yenilendi"));
        using (var db = NewDb())
        {
            Assert.Equal(users["i1"].FullName, db.AuditLogs.Single(a => a.Action == "Kullanıcı yerine geçildi").Subject);
            var log = db.AuditLogs.Single(a => a.Action == "Tekrar sınavı açıldı");
            Assert.Equal($"{users["admin"].FullName} ({users["i1"].FullName} adına)", log.UserName);
            Assert.Equal("Sınav yenilendi · Yönetici müdahalesi: Hoca izinde, not düzeltmesi", log.Reason);
        }
    }

    [Fact]
    public async Task Second_exam_of_same_type_needs_reason_or_old_one_deleted()
    {
        var i1 = As("i1");
        var id = courses["i1"].Id;
        var first = await i1.Courses.CreateExamAsync(id, new CreateExamRequest(ExamType.Final, ExamFormat.MultipleChoice));
        Assert.Equal(409, await StatusOf(() => i1.Courses.CreateExamAsync(id, new CreateExamRequest(ExamType.Final, ExamFormat.MultipleChoice, "  "))));
        await i1.Courses.CreateExamAsync(id, new CreateExamRequest(ExamType.Midterm, ExamFormat.MultipleChoice)); // başka tür serbest

        var repeat = await i1.Courses.CreateExamAsync(id, new CreateExamRequest(ExamType.Final, ExamFormat.OpenEnded, "Sınav kâğıtları kayboldu"));
        using (var db = NewDb())
        {
            var log = db.AuditLogs.Single(a => a.Action == "Tekrar sınavı açıldı");
            Assert.Equal(repeat.Id, log.ExamId);
            Assert.Equal("Final 2", log.Subject);
            Assert.Equal("Sınav kâğıtları kayboldu", log.Reason);
        }

        // Eskiler çöp kutusuna taşınınca gerekçesiz yeni giriş açılır.
        await i1.Exams.DeleteAsync(first.Id, "test gerekçesi");
        await i1.Exams.DeleteAsync(repeat.Id, "test gerekçesi");
        await i1.Courses.CreateExamAsync(id, new CreateExamRequest(ExamType.Final, ExamFormat.MultipleChoice));
    }

    [Fact]
    public async Task Mixed_exam_scores_optic_part_and_keeps_open_scores_entered_by_hand_or_excel()
    {
        var i1 = As("i1");
        var exam = await i1.Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Midterm, ExamFormat.Mixed));
        await i1.Exams.UploadAsync(exam.Id,
            new[] { new UploadedOptic("a.txt", Text($"{"CEVAP ANAHTARI",-24}AB\n{"ALI",-13}V{"233301001",-9} AB\n{"VELI",-13}V{"233301002",-9} AC\n"), "A") },
            new[] { new UploadedFile("l.xlsx", ClassList(("233301001", "Ali"), ("233301002", "Veli"))) });

        SaveAnswerKeyRequest Key(List<decimal>? open) => new(100, false, [new BookletKeyRequest("A", ["A", "B"], [20, 20])], null, open);
        Assert.Equal(400, await StatusOf(() => i1.Exams.SaveAnswerKeyAsync(exam.Id, Key(null))));           // klasik soru yok
        Assert.Equal(400, await StatusOf(() => i1.Exams.SaveAnswerKeyAsync(exam.Id, Key([30, 20]))));       // toplam 90
        var saved = await i1.Exams.SaveAnswerKeyAsync(exam.Id, Key([30, 30]));
        Assert.Equal([false, false, true, true], saved.Questions.Select(q => q.Open));

        var students = (await i1.Exams.StudentsAsync(exam.Id)).ToDictionary(s => s.StudentNo);
        Assert.Equal((40m, 20m), (students["233301001"].RawScore, students["233301002"].RawScore));
        var ali = students["233301001"].Id;
        Assert.Equal(400, await StatusOf(() => i1.Exams.QuestionScoresAsync(exam.Id, [new(ali, new() { [1] = 5 })])));  // optik sorusu
        Assert.Equal(400, await StatusOf(() => i1.Exams.QuestionScoresAsync(exam.Id, [new(ali, new() { [3] = 31 })]))); // puanı aşıyor
        await i1.Exams.QuestionScoresAsync(exam.Id, [new(ali, new() { [3] = 25, [4] = 30 })]);

        // Excel: şablonda klasik soru sütunları; doldurulan dosyadan puanlar, listede olmayan numara bildirilir.
        using (var template = new XLWorkbook(new MemoryStream(await i1.Exams.QuestionScoresTemplateAsync(exam.Id))))
            Assert.Equal(["Öğrenci No", "Ad Soyad", "S3 (/30)", "S4 (/30)"], template.Worksheets.First().Row(1).CellsUsed().Select(c => c.GetString()));
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("x");
        ws.Cell(1, 1).Value = "Puan listesi"; // üstte açıklama satırı olabilir
        ws.Cell(2, 1).Value = "Öğrenci No"; ws.Cell(2, 2).Value = "S3"; ws.Cell(2, 3).Value = "Soru 4";
        ws.Cell(3, 1).Value = "233301002"; ws.Cell(3, 2).Value = 10; ws.Cell(3, 3).Value = "15,5";
        ws.Cell(4, 1).Value = "999999999"; ws.Cell(4, 2).Value = 5;
        var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        var result = await i1.Exams.QuestionScoresExcelAsync(exam.Id, ms, "puanlar.xlsx");
        Assert.Equal(1, result.Updated);
        Assert.Equal(["999999999"], result.Unknown);

        // Anahtar yeniden kaydedilince optik kısmı yeniden puanlanır, klasik puanlar korunur.
        await i1.Exams.SaveAnswerKeyAsync(exam.Id, Key([30, 30]));
        students = (await i1.Exams.StudentsAsync(exam.Id)).ToDictionary(s => s.StudentNo);
        Assert.Equal((95m, 45.5m), (students["233301001"].RawScore, students["233301002"].RawScore));
        var report = await i1.Exams.ReportAsync(exam.Id);
        var veli = report.Students.Single(s => s.StudentNo == "233301002");
        Assert.Equal([("A", false), ("C", false), ("", true), ("", true)], veli.Answers.Select(a => (a.Answer, a.Open)));
    }

    [Fact]
    public async Task Mixed_exam_classic_questions_can_sit_between_multiple_choice_ones()
    {
        var i1 = As("i1");
        var exam = await i1.Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Midterm, ExamFormat.Mixed));
        await i1.Exams.UploadAsync(exam.Id,
            new[] { new UploadedOptic("a.txt", Text($"{"CEVAP ANAHTARI",-24}AB\n{"ALI",-13}V{"233301001",-9} AC\n"), "A") },
            new[] { new UploadedFile("l.xlsx", ClassList(("233301001", "Ali"))) });

        SaveAnswerKeyRequest Key(List<int>? nos) => new(100, false, [new BookletKeyRequest("A", ["A", "B"], [20, 20])], null, [30, 30], nos);
        Assert.Equal(400, await StatusOf(() => i1.Exams.SaveAnswerKeyAsync(exam.Id, Key([1, 1]))));  // tekrar
        Assert.Equal(400, await StatusOf(() => i1.Exams.SaveAnswerKeyAsync(exam.Id, Key([1, 5]))));  // aralık dışı
        // Soru 1 ve 3 klasik; optikteki 1. ve 2. cevap Soru 2 ve 4'tür.
        var saved = await i1.Exams.SaveAnswerKeyAsync(exam.Id, Key([3, 1]));
        Assert.Equal([true, false, true, false], saved.Questions.Select(q => q.Open));
        Assert.Equal([30m, 20m, 30m, 20m], saved.Questions.Select(q => q.Points));

        var ali = (await i1.Exams.StudentsAsync(exam.Id)).Single();
        Assert.Equal(20m, ali.RawScore); // A doğru (Soru 2), C yanlış (Soru 4)
        await i1.Exams.QuestionScoresAsync(exam.Id, [new(ali.Id, new() { [1] = 10, [3] = 5 })]);
        var row = (await i1.Exams.ReportAsync(exam.Id)).Students.Single();
        Assert.Equal([("", true), ("A", false), ("", true), ("C", false)], row.Answers.Select(a => (a.Answer, a.Open)));
    }

    [Fact]
    public async Task Each_booklet_keeps_its_own_question_paper()
    {
        var i1 = As("i1");
        var exam = await i1.Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Midterm, ExamFormat.MultipleChoice));
        await i1.Exams.SaveDocumentAsync(exam.Id, new UploadedFile("a.pdf", Text("%PDF-a")));
        await i1.Exams.SaveDocumentAsync(exam.Id, new UploadedFile("b.pdf", Text("%PDF-b")), "b");

        Assert.Equal([("A", "a.pdf"), ("B", "b.pdf")], (await i1.Exams.GetAsync(exam.Id)).Documents.Select(d => (d.Booklet, d.FileName)));
        Assert.Equal("b.pdf", (await i1.Exams.DocumentAsync(exam.Id, "B")).FileName);
        await i1.Exams.DeleteDocumentAsync(exam.Id, "A");
        Assert.Equal("b.pdf", Assert.Single((await i1.Exams.GetAsync(exam.Id)).Documents).FileName);
    }

    [Fact]
    public async Task Mixed_exam_edits_do_not_lose_or_shift_open_scores_and_outcome_links()
    {
        var i1 = As("i1");
        var course = courses["i1"].Id;
        var outcome = (await i1.Courses.AddOutcomeAsync(course, new CreateOutcomeRequest("Çıktı"))).Id;
        var exam = await i1.Courses.CreateExamAsync(course, new CreateExamRequest(ExamType.Midterm, ExamFormat.Mixed));
        Task Upload(string? reason = null) => i1.Exams.UploadAsync(exam.Id,
            new[] { new UploadedOptic("a.txt", Text($"{"CEVAP ANAHTARI",-24}AB\n{"ALI",-13}V{"233301001",-9} AB\n"), "A") },
            new[] { new UploadedFile("l.xlsx", ClassList(("233301001", "Ali"), ("233301002", "Veli"))) }, reason);
        await Upload();

        // Eksi puan ve çoktan seçmeliye puan bırakmayan klasik dağılım reddedilir.
        Assert.Equal(400, await StatusOf(() => i1.Exams.SaveAnswerKeyAsync(exam.Id,
            new(100, false, [new BookletKeyRequest("A", ["A", "B"], [-10, -10])], null, [60, 60]))));

        await i1.Exams.SaveAnswerKeyAsync(exam.Id, new(100, false, [new BookletKeyRequest("A", ["A", "B"], [20, 20])], null, [30, 30]));
        var students = (await i1.Exams.StudentsAsync(exam.Id)).ToDictionary(s => s.StudentNo);
        var (ali, veli) = (students["233301001"].Id, students["233301002"].Id);
        await i1.Exams.QuestionScoresAsync(exam.Id, [new(ali, new() { [3] = 11, [4] = 12 }), new(veli, new() { [3] = 5 })]);

        // Yanlışlıkla puan girilen devamsız öğrencinin puanı silinebilir; yeniden "girmedi" olur.
        await i1.Exams.QuestionScoresAsync(exam.Id, [new(veli, new(), null, [3])]);
        Assert.Equal(1, (await i1.Exams.ReportAsync(exam.Id)).AttendedCount);

        // Çoktan seçmeli soru sayısı 2'den 3'e çıkınca klasik puanlar aynı klasik soruda (4 ve 5) kalır.
        await i1.Exams.SaveAnswerKeyAsync(exam.Id, new(100, false, [new BookletKeyRequest("A", ["A", "B", "C"], [10, 10, 20])], null, [30, 30]));
        var scores = (await i1.Exams.StudentsAsync(exam.Id)).Single(s => s.Id == ali).QuestionScores;
        Assert.Equal((11m, 12m), (scores[4], scores[5]));

        // Dosyalar yeniden yüklenince klasik sorular ve ÖÇ eşleşmeleri korunur.
        await i1.Exams.SaveAnswerKeyAsync(exam.Id, new(100, false, [new BookletKeyRequest("A", ["A", "B"], [20, 20])], null, [30, 30]));
        await i1.Exams.SaveQuestionOutcomesAsync(exam.Id, new SaveQuestionOutcomesRequest([new("A", 1, outcome), new("A", 4, outcome)]));
        await Upload("liste güncellendi");
        var detail = await i1.Exams.GetAsync(exam.Id);
        Assert.Equal([false, false, true, true], detail.Questions.Select(q => q.Open));
        Assert.Equal([20m, 20m, 30m, 30m], detail.Questions.Select(q => q.Points));
        Assert.Equal(2, detail.QuestionOutcomes.Count);
    }

    [Fact]
    public async Task Sso_login_matches_registered_active_user_by_email_and_retires_temporary_password()
    {
        string[] none = [];
        var r = await As(null).Accounts.SsoLoginAsync(" I1@X.EDU.TR ", ["x.edu.tr"]); // büyük/küçük harf ve boşluk önemsiz
        Assert.Equal("i1@x.edu.tr", r.User.Email);
        Assert.False(string.IsNullOrEmpty(r.Token));

        Assert.Equal(401, await StatusOf(() => As(null).Accounts.SsoLoginAsync("i1@x.edu.tr", ["selcuk.edu.tr"])));   // alan adı dışı
        Assert.Equal(401, await StatusOf(() => As(null).Accounts.SsoLoginAsync("yok@x.edu.tr", none)));               // hesap otomatik açılmaz
        Assert.Equal(401, await StatusOf(() => As(null).Accounts.SsoLoginAsync(null, none)));                         // e-posta talebi yok
        using (var db = NewDb())
        {
            var i2 = db.Users.Single(u => u.Email == "i2@x.edu.tr");
            i2.IsActive = false;
            var i3 = db.Users.Single(u => u.Email == "i3@x.edu.tr");
            i3.MustChangePassword = true; // e-postayla geçici şifre gönderilmiş, henüz değiştirilmemiş
            db.SaveChanges();
        }
        Assert.Equal(401, await StatusOf(() => As(null).Accounts.SsoLoginAsync("i2@x.edu.tr", none)));                // pasif hesap

        var i3Login = await As(null).Accounts.SsoLoginAsync("i3@x.edu.tr", none);
        Assert.False(i3Login.User.MustChangePassword);
        Assert.Equal(401, await StatusOf(() => As(null).Accounts.LoginAsync(new LoginRequest("i3@x.edu.tr", Password)))); // geçici şifre artık geçmez
    }

    // ---------- Yönerge kabul kriterleri (madde numaraları yönergedeki sırayla) ----------

    /// <summary>Anahtarı AB olan 2 soruluk sınav: Ali AB (100), Veli A_ (50), Ayşe CD (0), Can listede var ama optikte yok.</summary>
    async Task<int> SmallExam(string who, int courseId, ExamType type = ExamType.Midterm)
    {
        var s = As(who);
        var e = await s.Courses.CreateExamAsync(courseId, new CreateExamRequest(type, ExamFormat.MultipleChoice));
        await s.Exams.UploadAsync(e.Id,
            new[] { new UploadedOptic("a.txt", Text($"{"CEVAP ANAHTARI",-24}AB\n{"ALI",-13}V{"233301001",-9} AB\n{"VELI",-13}V{"233301002",-9} A \n{"AYSE",-13}V{"233301003",-9} CD\n"), "A") },
            new[] { new UploadedFile("l.xlsx", ClassList(("233301001", "Ali"), ("233301002", "Veli"), ("233301003", "Ayşe"), ("233301004", "Can"))) });
        return e.Id;
    }

    /// <summary>Öğretim elemanının analizi bölüm başkanına göndermesinin kısayolu (gönderim kuralı ayrı testte).</summary>
    async Task Share(int examId)
    {
        var db = As("admin").Db;
        (await db.Exams.FindAsync(examId))!.AnalysisSentAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Kabul_1_instructor_and_head_cannot_reach_other_courses_and_departments()
    {
        var other = await SmallExam("i2", courses["i2"].Id); // i2: aynı fakülte, başka bölüm (D2)
        foreach (var who in new[] { "i1", "head1" })
        {
            Assert.Equal(who == "head1" ? 403 : 404, await StatusOf(() => As(who).Courses.GetAsync(courses["i2"].Id))); // başkan ders sayfasına hiç giremez
            Assert.Equal(404, await StatusOf(() => As(who).Exams.GetAsync(other)));
            Assert.Equal(404, await StatusOf(() => As(who).Exams.ReportAsync(other)));
            Assert.Equal(404, await StatusOf(() => As(who).Exams.StudentsAsync(other)));
            Assert.Equal(404, await StatusOf(() => As(who).Exams.UpdateScoresAsync(other, [])));
        }
        // Bölüm başkanı kendi bölümünü okur ama değiştiremez; dekan fakültesini okur, başka fakülteyi göremez.
        var own = await SmallExam("i1", courses["i1"].Id);
        await Share(own); // bölüm başkanı analizi, gönderilince görür
        Assert.NotNull(await As("head1").Exams.ReportAsync(own));
        Assert.Equal(403, await StatusOf(() => As("head1").Exams.UpdateScoresAsync(own, [])));
        Assert.NotNull(await As("dean1").Exams.ReportAsync(other));
        Assert.Equal(404, await StatusOf(() => As("dean1").Courses.GetAsync(courses["i3"].Id)));
    }

    [Fact]
    public async Task Kabul_3_bologna_import_of_new_year_does_not_touch_last_years_course_or_results()
    {
        var d1 = users["head1"].DepartmentId!.Value;
        int oldId;
        using (var db = NewDb())
        {
            var old = new Course { Code = "3309", Name = "ESKİ AD", AcademicYear = "2025-2026", DepartmentId = d1, InstructorId = users["i1"].Id };
            old.Outcomes.Add(new LearningOutcome { OrderNo = 1, Description = "Eski ÖÇ" });
            db.Courses.Add(old);
            db.SaveChanges();
            oldId = old.Id;
        }
        var exam = await SmallExam("i1", oldId);
        var before = await As("i1").Exams.ReportAsync(exam);

        var fake = new FakeBologna { Courses = [new("3309", "YENİ AD", 1, 5, false, "d1")], Details = { ["d1"] = new(3, 0, 5, ["Yeni ÖÇ 1", "Yeni ÖÇ 2"]) } };
        await Bologna("admin", fake).SetDepartmentProgramAsync(d1, new("p1"));
        await Bologna("head1", fake).ImportAsync(new BolognaImportRequest("2026-2027", ["3309"], "Bologna güncellemesi"));

        var old2 = await As("i1").Courses.GetAsync(oldId);
        Assert.Equal("ESKİ AD", old2.Course.Name);
        Assert.Equal(["Eski ÖÇ"], old2.Outcomes.Select(o => o.Description));
        var after = await As("i1").Exams.ReportAsync(exam);
        Assert.Equal((before.Stats.Mean, before.PassRate, before.Outcomes.Single().Description), (after.Stats.Mean, after.PassRate, after.Outcomes.Single().Description));
        Assert.Contains(await As("head1").Courses.ListAsync("2026-2027"), c => c.Code == "3309" && c.Name == "YENİ AD");
    }

    [Fact]
    public async Task Kabul_5_answer_key_misread_by_ai_can_be_corrected_and_scores_follow()
    {
        var exam = await SmallExam("i1", courses["i1"].Id);
        var i1 = As("i1"); // As() oturumu async akışa bağlar: yardımcıdan sonra açılmalı
        await i1.Exams.SaveDocumentAsync(exam, new UploadedFile("sorular.pdf", Text("%PDF")));
        ai.NextKey = [new(1, "B", ""), new(2, "B", "")]; // 1. soru yanlış okundu (doğrusu A)
        var read = await i1.Exams.ReadAnswerKeyAsync(exam, "A", 2);

        await i1.Exams.SaveAnswerKeyAsync(exam, new SaveAnswerKeyRequest(100, false, [new BookletKeyRequest("A", read.Answers.ToList(), [50, 50])]));
        Assert.Equal(50m, (await i1.Exams.StudentsAsync(exam)).Single(s => s.StudentNo == "233301001").RawScore);
        await i1.Exams.SaveAnswerKeyAsync(exam, new SaveAnswerKeyRequest(100, false, [new BookletKeyRequest("A", ["A", "B"], [50, 50])])); // hoca düzeltir
        Assert.Equal(100m, (await i1.Exams.StudentsAsync(exam)).Single(s => s.StudentNo == "233301001").RawScore);
        Assert.Equal(["A", "B"], (await i1.Exams.GetAsync(exam)).AnswerKeys.Single().Answers);
    }

    [Fact]
    public async Task Kabul_6_one_question_can_measure_several_outcomes_without_double_counting_the_score()
    {
        var exam = await SmallExam("i1", courses["i1"].Id);
        var i1 = As("i1");
        var o = (await i1.Courses.GetAsync(courses["i1"].Id)).Outcomes.OrderBy(x => x.OrderNo).Select(x => x.Id).ToList();
        await i1.Exams.SaveQuestionOutcomesAsync(exam, new SaveQuestionOutcomesRequest([new("A", 1, o[0]), new("A", 1, o[1]), new("A", 2, o[1])]));

        var r = await i1.Exams.ReportAsync(exam);
        Assert.Equal([1], r.Outcomes[0].QuestionNos["A"]);
        Assert.Equal([1, 2], r.Outcomes[1].QuestionNos["A"]);
        Assert.Equal(66.67m, r.Outcomes[0].SuccessRate);  // 1. soru: Ali ve Veli doğru, Ayşe yanlış
        Assert.Equal(50m, r.Outcomes[1].SuccessRate);     // (100 + 50 + 0) / 300
        Assert.Equal(50m, r.Students.Single(s => s.StudentNo == "233301002").Score); // puan soru başına bir kez sayılır
    }

    [Fact]
    public async Task Kabul_7_and_9_grade_correction_reaches_statistics_and_downloaded_excel_matches_screen()
    {
        var exam = await SmallExam("i1", courses["i1"].Id);
        var i1 = As("i1");
        var ayse = (await i1.Exams.StudentsAsync(exam)).Single(s => s.StudentNo == "233301003").Id;
        var can = (await i1.Exams.StudentsAsync(exam)).Single(s => s.StudentNo == "233301004").Id;
        await i1.Exams.ManualEntryAsync(exam, can, new ManualEntryRequest(null, null, false, AbsenceReason: "Mazeretli"));

        var before = await i1.Exams.ReportAsync(exam);
        await i1.Exams.UpdateScoresAsync(exam, [new StudentScoreUpdate(ayse, 80, 0)]);
        var r = await i1.Exams.ReportAsync(exam);
        Assert.Equal((50m, 76.67m), (before.Stats.Mean, r.Stats.Mean)); // (100 + 50 + 0)/3 → (100 + 50 + 80)/3
        Assert.Equal((66.67m, 100m), (before.PassRate, r.PassRate));
        Assert.Equal(80m, r.Students.Single(s => s.StudentNo == "233301003").Score);

        using var wb = new XLWorkbook(new MemoryStream(ExcelExport.ExamReport(r)));
        decimal Summary(string label) => wb.Worksheet("Özet").RowsUsed().Single(x => x.Cell(1).GetString() == label).Cell(2).GetValue<decimal>();
        Assert.Equal((r.Stats.Mean, r.Stats.Median, r.Stats.StdDev, r.PassRate, (decimal)r.AttendedCount, (decimal)r.EnrolledCount),
            (Summary("Ortalama"), Summary("Medyan"), Summary("Standart Sapma"), Summary("Başarı Oranı (%)"), Summary("Sınava Giren"), Summary("Kayıtlı Öğrenci")));
        var sheet = wb.Worksheet("Öğrenciler").RowsUsed().Skip(1).ToDictionary(x => x.Cell(1).GetString(), x => x.Cell(4).GetValue<decimal>());
        Assert.Equal(r.Students.ToDictionary(s => s.StudentNo, s => s.Score), sheet);
        var questions = wb.Worksheet("Sorular").RowsUsed().Skip(1).Select(x => x.Cell(6).GetValue<decimal>()).ToList();
        Assert.Equal(r.Questions.Select(q => q.SuccessRate), questions);
        var absent = wb.Worksheet("Sınava Girmeyenler").RowsUsed().Skip(1).Select(x => x.Cell(1).GetString()).ToList();
        Assert.Equal(["233301004"], absent);
    }

    [Fact]
    public async Task Term_list_carries_students_mean_and_pass_rate_for_comparison()
    {
        var c = courses["i1"];
        await CompletedExam(c.Id, ExamType.Midterm);
        var row = (await As("dean1").Terms.ListAsync()).Single(t => t.AcademicYear == c.AcademicYear && t.Season == c.Season);
        Assert.True(row.Students > 0);
        Assert.InRange(row.MeanScore!.Value, 0, 100);
        Assert.InRange(row.PassRate!.Value, 0, 100);
        Assert.Null((await As("dean1").Terms.ListAsync()).First(t => t.CourseCount == 0).MeanScore); // sınavsız dönemde karşılaştırma verisi yok
    }

    [Fact]
    public async Task Improvement_measures_are_recorded_per_exam_with_audit_and_scope()
    {
        var c = courses["i1"];
        var id = await CompletedExam(c.Id, ExamType.Midterm);
        Svc MeasureSvc(string who) { var x = As(who); return new Svc(new MeasureService(x.Db, x.Access, x.Audit, x.Terms)); }
        var i1 = MeasureSvc("i1").S;
        var list = await i1.AddAsync(id, new SaveMeasureRequest("  Soru 2 yeniden anlatılacak  ", null));
        var m = Assert.Single(list);
        Assert.Equal(("Soru 2 yeniden anlatılacak", MeasureStatus.Planned, null), (m.Text, m.Status, m.After));
        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() => i1.AddAsync(id, new SaveMeasureRequest(" ", null)))).Status);
        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() => i1.AddAsync(id, new SaveMeasureRequest("x", 999999)))).Status); // başka dersin/olmayan çıktı
        list = await i1.UpdateAsync(id, m.Id, new SaveMeasureRequest("Soru 2 yeniden anlatıldı", null, MeasureStatus.Applied));
        Assert.Equal(MeasureStatus.Applied, Assert.Single(list).Status);
        var audits = await As("i1").Audit.ListAsync(c.Id);
        Assert.Contains(audits, a => a.Action == "İyileştirme önlemi eklendi");
        Assert.Contains(audits, a => a.Action == "İyileştirme önlemi güncellendi");
        // Başkalarının dersine erişilmez; bölüm başkanı gönderilmiş analizde önlemleri okur ama ekleyemez.
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => MeasureSvc("i2").S.ListAsync(id))).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => MeasureSvc("head1").S.ListAsync(id))).Status); // gönderilmedi
        await Share(id);
        Assert.Single(await MeasureSvc("head1").S.ListAsync(id));
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => MeasureSvc("head1").S.AddAsync(id, new SaveMeasureRequest("x", null)))).Status);
        Assert.Empty(await i1.DeleteAsync(id, m.Id));
        Assert.Contains(await As("i1").Audit.ListAsync(c.Id), a => a.Action == "İyileştirme önlemi silindi");
    }

    [Fact]
    public async Task Student_data_can_be_exported_and_anonymized_by_admin_only()
    {
        await CompletedExam(courses["i1"].Id, ExamType.Midterm);
        Svc PrivacySvc(string who) { var x = As(who); return new Svc(null!, new PrivacyService(x.Db, x.Access, x.Audit)); }
        string no;
        using (var db = NewDb()) no = db.ExamStudents.First().StudentNo;
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => PrivacySvc("i1").P.ExportAsync(no))).Status);
        var admin = PrivacySvc("admin").P;
        Assert.NotEmpty(await admin.ExportAsync(no));
        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() => admin.AnonymizeAsync(no, " "))).Status);
        Assert.True(await admin.AnonymizeAsync(no, "KVKK başvurusu 1") > 0);
        using var check = NewDb();
        Assert.DoesNotContain(check.ExamStudents, s => s.StudentNo == no);
        Assert.Contains(check.ExamStudents, s => s.FullName == "Anonim");
        Assert.Contains(check.AuditLogs, a => a.Action == "Öğrenci verisi anonimleştirildi");
    }

    sealed record Svc(MeasureService S, PrivacyService? P = null);

    async Task<int> CompletedExam(int courseId, ExamType type)
    {
        var id = await SmallExam("i1", courseId, type);
        await As("i1").Exams.SaveQuestionOutcomesAsync(id, new SaveQuestionOutcomesRequest([]));
        return id;
    }

    [Fact]
    public async Task Report_has_header_exemplars_word_export_anonymous_option_question_bank_and_overview_export()
    {
        var c = courses["i1"];
        var id = await CompletedExam(c.Id, ExamType.Midterm);
        var i1 = As("i1");
        var r = await i1.Exams.ReportAsync(id);
        Assert.Equal(c.AcademicYear, r.Header!.AcademicYear);
        Assert.False(string.IsNullOrEmpty(r.Header.Instructor));
        // Örnek kâğıtlar: en yüksek, medyan, en düşük.
        Assert.Equal(["Yüksek", "Orta", "Düşük"], r.Exemplars!.Select(x => x.Level));
        Assert.Equal(["233301001", "233301002", "233301003"], r.Exemplars!.Select(x => x.StudentNo));

        // Kimlik gizleme: öğrenci numarası kimlik sayılmaz (kalır); optikle gelen ad baş harflere, ek alan "•••"e iner.
        var anon = ReportBuilder.Anonymize(r with { Students = r.Students.Select(st => st with { Extra = "TC 12345678901" }).ToList(), ExtraLabel = "Kimlik" });
        Assert.Equal(r.Students.Select(st => st.StudentNo), anon.Students.Select(st => st.StudentNo));
        Assert.Contains(anon.Students, st => st.FullName == "A.");
        Assert.DoesNotContain(anon.Students, st => st.FullName.Length > 4);
        Assert.All(anon.Students, st => Assert.Equal("•••", st.Extra));

        // Word ve Excel çıktıları üst bilgiyi taşır.
        using (var pkg = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(new MemoryStream(WordExport.ExamReport(r)), false))
        {
            var text = pkg.MainDocumentPart!.Document.InnerText;
            Assert.Contains(c.Code, text);
            Assert.Contains(r.Header.Instructor, text);
            Assert.Contains("233301001", text);
        }
        using (var pkg = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(new MemoryStream(WordExport.ExamReport(anon)), false))
        {
            var masked = pkg.MainDocumentPart!.Document.InnerText;
            Assert.Contains("233301001", masked); // numara kimlik değil
            Assert.DoesNotContain("12345678901", masked); // ek alan maskeli
            Assert.Contains("Kimlik", masked); // ek alan sütunu
        }
        using var wb = new XLWorkbook(new MemoryStream(ExcelExport.ExamReport(r)));
        Assert.Contains(wb.Worksheet("Özet").RowsUsed(), x => x.Cell(1).GetString() == "Öğretim Elemanı" && x.Cell(2).GetString() == r.Header.Instructor);

        // Soru bankası: sorular başarılarıyla, kendi dersinin yıllarından.
        var bank = await i1.Courses.QuestionBankAsync(c.Id);
        Assert.Equal(r.Questions.Count, bank.Count);
        Assert.All(bank, b => Assert.Equal(c.AcademicYear, b.AcademicYear));
        Assert.Equal(404, await StatusOf(() => As("i2").Courses.QuestionBankAsync(c.Id))); // başkasının dersi

        // Bölüm raporu (Excel) toplu rapordur: öğrenci kimliği içermez.
        var overview = await new OverviewService(As("head1").Db, As("head1").Access, As("head1").Terms).GetAsync(c.AcademicYear, null);
        using var ow = new XLWorkbook(new MemoryStream(ExcelExport.Overview(overview)));
        Assert.Contains(ow.Worksheet("Dersler").RowsUsed(), x => x.Cell(2).GetString() == c.Code);
        Assert.DoesNotContain("Ali", string.Join(' ', ow.Worksheets.SelectMany(w => w.CellsUsed()).Select(x => x.GetString())));
    }

    [Fact]
    public async Task Mudek_report_carries_outcome_results_to_program_outcomes_through_bologna_links()
    {
        var c = courses["i1"];
        var i1 = As("i1");
        var o = (await i1.Courses.GetAsync(c.Id)).Outcomes.OrderBy(x => x.OrderNo).Select(x => x.Id).ToList();
        var mid = await CompletedExam(c.Id, ExamType.Midterm);
        var fin = await CompletedExam(c.Id, ExamType.Final);
        await i1.Exams.SaveQuestionOutcomesAsync(fin, new SaveQuestionOutcomesRequest([new("A", 1, o[0]), new("A", 2, o[1])]));
        // Bölüm başkanı yalnız kendisine gönderilen analizleri görür.
        var send = new AnalysisService(As("i1").Db, As("i1").Access, As("i1").Audit);
        foreach (var e in new[] { mid, fin })
        {
            await i1.Exams.SaveImprovementNoteAsync(e, new SaveImprovementNoteRequest("Not."));
            await send.SendAsync(e, null);
        }
        var db = As("admin").Db;
        db.ProgramOutcomes.AddRange(new ProgramOutcome { DepartmentId = c.DepartmentId, No = 1, Description = "PÇ bir" },
            new ProgramOutcome { DepartmentId = c.DepartmentId, No = 2, Description = "PÇ iki" });
        (await db.LearningOutcomes.FindAsync(o[0]))!.ProgramLinks = "1,2";
        (await db.LearningOutcomes.FindAsync(o[1]))!.ProgramLinks = "2";
        await db.SaveChangesAsync();

        var r = await new MudekService(As("head1").Db, As("head1").Access, As("head1").Terms).GetAsync(c.AcademicYear, null);
        Assert.Equal([1, 2], r.ProgramOutcomes.Select(p => p.No));
        Assert.Single(r.ProgramOutcomes[0].Contributions);
        Assert.Equal(2, r.ProgramOutcomes[1].Contributions.Count);
        Assert.Equal(1, r.EvaluatedCourseCount);
        Assert.NotNull(r.ProgramOutcomes[0].Rate);
        Assert.Equal(404, await StatusOf(() => new MudekService(As("dean1").Db, As("dean1").Access, As("dean1").Terms).GetAsync(c.AcademicYear, c.DepartmentId + 999)));
        Assert.Equal(403, await StatusOf(() => new MudekService(As("i1").Db, As("i1").Access, As("i1").Terms).GetAsync(c.AcademicYear, null)));
        using var wb = new XLWorkbook(new MemoryStream(ExcelExport.Mudek(r)));
        Assert.Contains(wb.Worksheet("Program Çıktıları").RowsUsed(), x => x.Cell(1).GetString() == "PÇ2");
        Assert.Equal(3, wb.Worksheet("ÖÇ Katkıları").RowsUsed().Count() - 1);
    }

    [Fact]
    public async Task Mudek_report_warns_about_courses_without_program_links()
    {
        var c = courses["i1"];
        var db = As("admin").Db;
        db.ProgramOutcomes.Add(new ProgramOutcome { DepartmentId = c.DepartmentId, No = 1, Description = "PÇ bir" });
        await db.SaveChangesAsync();

        var r = await new MudekService(As("head1").Db, As("head1").Access, As("head1").Terms).GetAsync(c.AcademicYear, null);

        Assert.Equal(0, r.EvaluatedCourseCount);
        Assert.Contains(r.Warnings, w => w.Contains("PÇ ilişkisi olmadığı için hesaba girmedi") && w.Contains(c.Code));
    }

    [Fact]
    public async Task Previous_evaluations_carry_the_result_of_that_exam_so_the_effect_of_measures_is_visible()
    {
        var c = courses["i1"];
        var old = await CompletedExam(c.Id, ExamType.Midterm);
        await As("i1").Exams.SaveImprovementNoteAsync(old, new SaveImprovementNoteRequest("Soru 2 yeniden anlatılacak."));
        var next = await CompletedExam(c.Id, ExamType.Final);
        var prev = (await As("i1").Exams.PreviousEvaluationsAsync(next)).Single();
        Assert.Equal(old, prev.ExamId);
        Assert.NotNull(prev.MeanPercent);
        Assert.NotNull(prev.PassRate);
    }

    [Fact]
    public async Task Password_change_invalidates_old_tokens_and_common_passwords_are_refused()
    {
        var login = await As(null).Accounts.LoginAsync(new LoginRequest("i1@x.edu.tr", Password));
        Assert.Equal("i1", (await As("i1", token: login.Token).Accounts.MeAsync()).FullName);
        Assert.Equal(400, await StatusOf(() => As("i1", token: login.Token).Accounts.ChangePasswordAsync(new ChangePasswordRequest(Password, "Abcdefg1"))));
        var changed = await As("i1", token: login.Token).Accounts.ChangePasswordAsync(new ChangePasswordRequest(Password, "Yeniparola9"));
        // Eski (çalınmış olabilecek) belirteç düşer, yenisi çalışır.
        Assert.Equal(401, await StatusOf(() => As("i1", token: login.Token).Accounts.MeAsync()));
        Assert.Equal("i1", (await As("i1", token: changed.Token).Accounts.MeAsync()).FullName);
        Assert.Contains(await As("admin").Audit.ListAsync(null), a => a.Action == "Şifre değiştirildi" && a.Subject!.Contains("i1@x.edu.tr"));
    }

    [Fact]
    public async Task Password_requests_from_different_ips_coexist_expire_and_approval_unlocks_the_account()
    {
        (AccountService Accounts, AppDbContext Db) From(string ip)
        {
            var db = NewDb();
            var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity()) };
            http.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(ip);
            var access = new AccessService(db, new HttpContextAccessor { HttpContext = http });
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:Key"] = "test-anahtari-en-az-otuz-iki-karakter-uzunlugunda", ["Jwt:Issuer"] = "test" }).Build();
            return (new AccountService(db, new AuthService(config), access, mail, new AuditService(db, access)), db);
        }

        await From("10.0.0.1").Accounts.ForgotPasswordAsync(new ForgotPasswordRequest("i1@x.edu.tr", "SifreBir1x"));
        await From("10.0.0.2").Accounts.ForgotPasswordAsync(new ForgotPasswordRequest("i1@x.edu.tr", "SifreIki2y"));
        await From("10.0.0.1").Accounts.ForgotPasswordAsync(new ForgotPasswordRequest("i1@x.edu.tr", "SifreBir3z")); // aynı IP kendi talebini yeniler
        var pending = await As("head1").Accounts.ResetsAsync(ResetStatus.Pending);
        Assert.Equal(["10.0.0.1", "10.0.0.2"], pending.Select(r => r.RequestIp).Order()); // biri diğerinin talebini silemedi
        Assert.Contains(await As("admin").Audit.ListAsync(null), a => a.Action == "Şifre talebi açıldı" && a.Reason == "IP 10.0.0.2");

        // Eski talep geçersiz olur; kilitli hesap onayla açılır; aynı hesabın diğer talepleri onayla düşer.
        var db = NewDb();
        var ip1 = pending.Single(r => r.RequestIp == "10.0.0.1");
        var ip2 = pending.Single(r => r.RequestIp == "10.0.0.2");
        (await db.PasswordResetRequests.FindAsync(ip1.Id))!.CreatedAt = DateTime.UtcNow.AddDays(-4);
        (await db.Users.FindAsync(users["i1"].Id))!.LockedUntil = DateTime.UtcNow.AddMinutes(10);
        await db.SaveChangesAsync();
        Assert.Equal([ip2.Id], (await As("head1").Accounts.ResetsAsync(ResetStatus.Pending)).Select(r => r.Id));
        Assert.Equal(400, await StatusOf(() => As("head1").Accounts.ResolveAsync(ip1.Id, approve: true)));

        await As("head1").Accounts.ResolveAsync(ip2.Id, approve: true);
        await As(null).Accounts.LoginAsync(new LoginRequest("i1@x.edu.tr", "SifreIki2y")); // kilit açıldı, yeni şifre geçerli
        Assert.Empty(await As("head1").Accounts.ResetsAsync(ResetStatus.Pending));
    }

    [Fact]
    public async Task Question_code_identifies_a_question_across_exams_and_survives_key_edits()
    {
        var c = courses["i1"];
        var id = await CompletedExam(c.Id, ExamType.Midterm);
        var i1 = As("i1");
        await i1.Exams.SetQuestionCodeAsync(id, "A", 1, " lim-01 ");
        Assert.Equal(400, await StatusOf(() => i1.Exams.SetQuestionCodeAsync(id, "A", 1, new string('x', 41))));
        Assert.Equal(404, await StatusOf(() => i1.Exams.SetQuestionCodeAsync(id, "A", 99, "X")));
        await Share(id); // bölüm başkanı analizi, gönderilince görür
        Assert.Equal(403, await StatusOf(() => As("head1").Exams.SetQuestionCodeAsync(id, "A", 1, "HACK"))); // başkan salt okur
        var row = (await i1.Courses.QuestionBankAsync(c.Id)).Single(b => b.No == 1);
        Assert.Equal(("LIM-01", true), (row.Code, row.CanEdit));
        Assert.Equal(403, await StatusOf(() => As("head1").Courses.QuestionBankAsync(c.Id))); // başkan ders sayfası verisini görmez

        // Cevap anahtarı düzenlenince (soru yeniden kurulur) kod numarasıyla korunur.
        await i1.Exams.SaveAnswerKeyAsync(id, new SaveAnswerKeyRequest(100, false, [new BookletKeyRequest("A", ["A", "B"], [60, 40])], "düzeltme"));
        Assert.Equal("LIM-01", (await i1.Courses.QuestionBankAsync(c.Id)).Single(b => b.No == 1).Code);
    }

    [Fact]
    public async Task Booklet_match_links_same_questions_once_in_bank_and_copies_outcomes()
    {
        var i1 = As("i1");
        var course = courses["i1"].Id;
        var oc = (await i1.Courses.AddOutcomeAsync(course, new CreateOutcomeRequest("Çıktı"))).Id;
        var exam = await i1.Courses.CreateExamAsync(course, new CreateExamRequest(ExamType.Midterm, ExamFormat.MultipleChoice));
        // A: 3 soru; B: A'nın 3. ve 1. sorusu yer değiştirmiş + bir yeni soru (B-2).
        await i1.Exams.UploadAsync(exam.Id,
            new[] { new UploadedOptic("a.txt", Text("CEVAP ANAHTARI          ABC\nALIVELI      V233301001 ABC\n"), "A"),
                    new UploadedOptic("b.txt", Text("CEVAP ANAHTARI          CDA\nCANOZTURK    V233301003 CDB\n"), "B") },
            new[] { new UploadedFile("l.xlsx", ClassList(("233301001", "Ali Veli"), ("233301003", "Can Öztürk"))) });
        Assert.Equal(400, await StatusOf(() => i1.Exams.MatchBookletsAsync(exam.Id))); // kağıt yokken karşılaştırılamaz
        await i1.Exams.SaveDocumentAsync(exam.Id, new UploadedFile("a.pdf", Text("%PDF-a")));
        await i1.Exams.SaveDocumentAsync(exam.Id, new UploadedFile("b.pdf", Text("%PDF-b")), "B");
        await i1.Exams.SaveQuestionOutcomesAsync(exam.Id, new SaveQuestionOutcomesRequest([new("A", 1, oc), new("A", 3, oc)]));

        ai.NextBooklets = [new("B", 1, 3), new("B", 2, 0), new("B", 3, 1), new("B", 9, 2), new("C", 1, 1)]; // B-9 ve C sistemde yok
        var m = await i1.Exams.MatchBookletsAsync(exam.Id);
        Assert.Equal("A", m.BaseBooklet);
        Assert.Equal([("B", 1, 3), ("B", 2, 0), ("B", 3, 1)], m.Pairs.Select(p => (p.Booklet, p.No, p.BaseNo)));
        Assert.Contains("2 soru A ile aynı (sırası farklı); farklı soru: B-2", Assert.Single(m.Summary));

        var qs = (await i1.Exams.GetAsync(exam.Id)).Questions.ToDictionary(q => $"{q.Booklet}{q.No}");
        var detail = await As("admin").Db.ExamQuestions.Where(q => q.ExamId == exam.Id).ToDictionaryAsync(q => $"{q.Booklet}{q.No}", q => q.BankCode);
        Assert.Equal(detail["A3"], detail["B1"]);
        Assert.Equal(detail["A1"], detail["B3"]);
        Assert.Null(detail["B2"]); // farklı soru kendi başına kalır
        // B'nin ÖÇ eşleşmesi boştu: A'daki eşinden geldi.
        var links = await As("admin").Db.QuestionOutcomes.Where(o => o.ExamId == exam.Id && o.Booklet == "B").Select(o => o.QuestionNo).OrderBy(n => n).ToListAsync();
        Assert.Equal([1, 3], links);

        // Soru bankası: eş sorular tek satır ve geçtiği kitapçıklar yazılı; kodu değişince eşi de değişir.
        await i1.Exams.SaveQuestionOutcomesAsync(exam.Id, new SaveQuestionOutcomesRequest([new("A", 1, oc), new("A", 3, oc), new("B", 1, oc), new("B", 3, oc)]));
        var bank = (await i1.Courses.QuestionBankAsync(course)).Where(b => b.ExamId == exam.Id).ToList();
        Assert.Equal(["A-1 · B-3", "A-2", "A-3 · B-1", "B-2"], bank.Select(b => b.Places).Order());
        await i1.Exams.SetQuestionCodeAsync(exam.Id, "A", 1, "giris-01");
        Assert.Equal("GIRIS-01", (await As("admin").Db.ExamQuestions.SingleAsync(q => q.ExamId == exam.Id && q.Booklet == "B" && q.No == 3)).BankCode);
    }

    [Fact]
    public async Task Head_who_also_teaches_switches_between_head_and_instructor_panels()
    {
        var head = users["head1"].Id;
        var me = await As("admin").Admin.UpdateUserAsync(head, new UpdateUserRequest("head1", UserRole.DepartmentHead, null, users["head1"].DepartmentId, true, AlsoInstructor: true));
        Assert.Equal([UserRole.DepartmentHead, UserRole.Instructor], me.Roles);
        Assert.Contains(await As("head1").Courses.InstructorsAsync(), x => x.Id == head); // ders atanabilir
        Assert.Equal(403, await StatusOf(() => As("head1").Courses.CreateAsync(new CreateCourseRequest("3398", "X", "2026-2027")))); // başkan panelinde ders açamaz
        await As("admin").Courses.AssignInstructorAsync(courses["i1"].Id, new AssignInstructorRequest(head));

        // Bölüm başkanı paneli: bölümün tüm dersleri, sınav girişi yok.
        Assert.Equal(403, await StatusOf(() => As("head1", UserRole.DepartmentHead).Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Midterm, ExamFormat.MultipleChoice))));
        // Öğretim elemanı paneli: yalnız kendi dersi, sınav girer; ana rol veritabanında değişmez.
        var teacher = As("head1", UserRole.Instructor);
        Assert.Equal([courses["i1"].Id], (await teacher.Courses.ListAsync(null)).Select(c => c.Id));
        await teacher.Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Midterm, ExamFormat.MultipleChoice));
        Assert.Equal(UserRole.DepartmentHead, (await NewDb().Users.FindAsync(head))!.Role);
        Assert.Equal(UserRole.Instructor, (await teacher.Accounts.MeAsync()).Role);

        var switched = await As("head1", UserRole.Instructor).Accounts.SwitchRoleAsync(UserRole.DepartmentHead);
        Assert.Equal((UserRole.DepartmentHead, 2), (switched.User.Role, switched.User.Roles!.Count));
        Assert.Equal(403, await StatusOf(() => As("head1").Accounts.SwitchRoleAsync(UserRole.Dean)));
        Assert.Equal(401, await StatusOf(() => As("i1", UserRole.DepartmentHead).Accounts.MeAsync())); // hesapta olmayan panel
        // Dersi varken ders vermeyi bırakamaz.
        Assert.Equal(400, await StatusOf(() => As("admin").Admin.UpdateUserAsync(head, new UpdateUserRequest("head1", UserRole.DepartmentHead, null, users["head1"].DepartmentId, true))));
        Assert.Equal(400, await StatusOf(() => As("admin").Admin.UpdateUserAsync(users["i1"].Id, new UpdateUserRequest("i1", UserRole.Instructor, null, users["i1"].DepartmentId, true, AlsoInstructor: true))));
    }

    Trash TrashOf(string who) { var x = As(who); return new Trash(x.Db, x.Access, x.Audit); }

    [Fact]
    public async Task Deleted_exam_and_course_go_to_trash_can_be_restored_and_are_purged_after_30_days()
    {
        var exam = await SmallExam("i1", courses["i1"].Id);
        await As("i1").Exams.DeleteAsync(exam, "test gerekçesi");
        Assert.Equal(404, await StatusOf(() => As("i1").Exams.GetAsync(exam)));
        Assert.DoesNotContain((await As("i1").Courses.GetAsync(courses["i1"].Id)).Exams, e => e.Id == exam);
        Assert.Equal(("Exam", exam), (Assert.Single(await TrashOf("i1").ListAsync()).Kind, (await TrashOf("i1").ListAsync())[0].Id));
        Assert.Empty(await TrashOf("i2").ListAsync());
        Assert.Equal(404, await StatusOf(() => TrashOf("i2").RestoreExamAsync(exam)));
        Assert.Equal(403, await StatusOf(() => TrashOf("head1").RestoreExamAsync(exam))); // okuyabilir, geri alamaz
        await TrashOf("i1").RestoreExamAsync(exam);
        Assert.Equal(4, (await As("i1").Exams.StudentsAsync(exam)).Count); // öğrenciler ve puanlar yerinde

        // Ders: silinince aynı ders yeniden açılabilir; ikisi birden açık olamaz.
        var id = courses["i1"].Id;
        await As("head1").Courses.DeleteAsync(id);
        Assert.Equal(404, await StatusOf(() => As("i1").Courses.GetAsync(id)));
        int again;
        using (var d = NewDb()) // aynı kod + yıl + hoca: çöpteki ders benzersizlik kuralına takılmaz
        {
            var c = new Course { Code = "330i1", Name = "Ders i1", AcademicYear = "2026-2027", DepartmentId = users["i1"].DepartmentId!.Value, InstructorId = users["i1"].Id };
            d.Courses.Add(c);
            await d.SaveChangesAsync();
            again = c.Id;
        }
        Assert.Equal(409, await StatusOf(() => TrashOf("i1").RestoreCourseAsync(id)));
        await As("head1").Courses.DeleteAsync(again);
        await TrashOf("i1").RestoreCourseAsync(id);
        Assert.Contains((await As("i1").Courses.GetAsync(id)).Exams, e => e.Id == exam);
        Assert.Contains(await As("i1").Audit.ListAsync(id), a => a.Action == "Ders geri alındı");

        // 30 günü dolan çöp kalıcı silinir, süresi dolmayan kalır.
        await As("i1").Exams.DeleteAsync(exam, "test gerekçesi");
        Assert.Equal(0, await Trash.PurgeAsync(NewDb(), DateTime.UtcNow.AddDays(29)));
        Assert.Equal(2, await Trash.PurgeAsync(NewDb(), DateTime.UtcNow.AddDays(31))); // sınav + yeniden açılıp silinen ders
        using var db = NewDb();
        Assert.False(await db.Exams.IgnoreQueryFilters().AnyAsync(e => e.Id == exam));
        Assert.False(await db.ExamStudents.AnyAsync(s => s.ExamId == exam));
        Assert.True(await db.Courses.AnyAsync(c => c.Id == id));
    }

    [Fact]
    public async Task Each_faculty_has_its_own_grading_rule_and_dean_changes_only_his()
    {
        var f1 = users["dean1"].FacultyId!.Value;
        var f2 = users["i3"].FacultyId!.Value;
        var g = await As("dean1").Admin.GradingAsync(f2); // dekan başka fakülteyi isteyemez: kendi fakültesi döner
        Assert.Equal((f1, true), (g.FacultyId, g.Inherited));
        var mine = g.Scale.Select(b => b.Min > 0 ? b with { Min = Math.Min(100, b.Min + 5) } : b).ToList();
        await As("dean1").Admin.SaveGradingAsync(g with { Scale = mine, FacultyId = f2 }); // istekteki fakülte yok sayılır
        var general = await As("admin").Admin.GradingAsync();
        Assert.NotEqual(mine, general.Scale);
        Assert.Equal((f2, true), ((await As("admin").Admin.GradingAsync(f2)).FacultyId, (await As("admin").Admin.GradingAsync(f2)).Inherited));
        var own = await As("admin").Admin.GradingAsync(f1);
        Assert.Equal(mine, own.Scale);
        Assert.False(own.Inherited);

        // F1 dersinde fakülte kuralı, F2 dersinde genel kural.
        var e1 = await SmallExam("i1", courses["i1"].Id);
        var e3 = await SmallExam("i3", courses["i3"].Id);
        Assert.Equal(mine, (await As("i1").Exams.GetAsync(e1)).LetterScale);
        Assert.Equal(general.Scale, (await As("i3").Exams.GetAsync(e3)).LetterScale);

        // Dönem kapanınca her fakültenin o anki kuralı donar.
        await As("admin").Terms.SetStatusAsync(new SetTermStatusRequest("2026-2027", TermSeason.Fall, TermStatus.Closed));
        await As("dean1").Admin.SaveGradingAsync(g with { Scale = general.Scale });
        await As("admin").Admin.SaveGradingAsync(general with { Scale = [new LetterGrades.Band("AA", 1), new LetterGrades.Band("FF", 0)] });
        Assert.Equal(mine, (await As("i1").Exams.GetAsync(e1)).LetterScale);
        Assert.Equal(general.Scale, (await As("i3").Exams.GetAsync(e3)).LetterScale);
        Assert.Contains("1 fakültenin kendi kuralı", (await As("admin").Terms.ListAsync()).First(t => t.Status == TermStatus.Closed).GradingSnapshot);
    }

    [Fact]
    public async Task Kabul_8_ai_suggestion_basis_uses_the_same_numbers_as_the_analysis_and_drops_unfounded_ones()
    {
        var exam = await SmallExam("i1", courses["i1"].Id);
        ai.NextImprovements = [new("A", 2, 0, "Soru 2'yi gözden geçirin."), new("", 0, 1, "ÖÇ1'e ağırlık verin.")]; // ÖÇ1 bu sınavda ölçülmedi
        var imp = await As("i1").Exams.SuggestImprovementsAsync(exam);
        var q2 = (await As("i1").Exams.ReportAsync(exam)).Questions.Single(q => q.No == 2);
        var s = Assert.Single(imp.Suggestions); // dayanağı veride olmayan öneri atıldı
        Assert.StartsWith($"Soru 2: başarı %{q2.SuccessRate.ToString("0.##", System.Globalization.CultureInfo.GetCultureInfo("tr-TR"))}", s.Basis);
        Assert.Contains($"Soru 2: başarı %", ai.LastStatistics); // yapay zekâ da aynı rapordan beslenir
    }

    [Fact]
    public async Task Account_locks_after_repeated_wrong_passwords_and_unlocks_when_lock_expires()
    {
        var accounts = As(null).Accounts;
        for (var i = 0; i < AccountService.MaxFailedLogins; i++)
            Assert.Equal(401, await StatusOf(() => As(null).Accounts.LoginAsync(new LoginRequest("i1@x.edu.tr", "yanlis-sifre1"))));
        Assert.Equal(423, await StatusOf(() => As(null).Accounts.LoginAsync(new LoginRequest("i1@x.edu.tr", Password)))); // kilitliyken doğru şifre de olmaz
        Assert.Contains(await As("admin").Audit.ListAsync(null), a => a.Action == "Hesap kilitlendi");
        using (var db = NewDb()) // süre doldu
        {
            (await db.Users.FindAsync(users["i1"].Id))!.LockedUntil = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }
        Assert.NotNull((await As(null).Accounts.LoginAsync(new LoginRequest("i1@x.edu.tr", Password))).Token);
        Assert.Equal(0, (await NewDb().Users.FindAsync(users["i1"].Id))!.FailedLogins); // başarılı giriş sayacı sıfırlar
        Assert.Equal(401, await StatusOf(() => accounts.LoginAsync(new LoginRequest("yok@x.edu.tr", "x")))); // olmayan hesap kilitlenmez, aynı yanıt
    }

    [Fact]
    public async Task Dean_manages_terms_departments_and_heads_of_own_faculty_only()
    {
        var f1 = users["dean1"].FacultyId!.Value;
        var f2 = users["i3"].FacultyId!.Value;
        // Dönem: dekan yalnız kendi fakültesini kapatır (istekteki fakülte yok sayılır); başka fakültenin dersi açık kalır.
        var list = await As("dean1").Terms.SetStatusAsync(new SetTermStatusRequest("2026-2027", TermSeason.Fall, TermStatus.Closed, FacultyId: f2));
        Assert.All(list, t => Assert.Equal(f1, t.FacultyId));
        Assert.Equal(403, await StatusOf(() => As("i1").Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Midterm, ExamFormat.MultipleChoice))));
        await As("i3").Courses.CreateExamAsync(courses["i3"].Id, new CreateExamRequest(ExamType.Midterm, ExamFormat.MultipleChoice));
        Assert.Equal(TermStatus.Open, (await As("admin").Terms.ListAsync(f2)).Single(t => t.AcademicYear == "2026-2027" && t.Season == TermSeason.Fall).Status);
        // Admin tüm fakülteler için arşivlerse dekan kendi kaydıyla yeniden açamaz.
        await As("admin").Terms.SetStatusAsync(new SetTermStatusRequest("2026-2027", TermSeason.Spring, TermStatus.Archived));
        Assert.Equal(409, await StatusOf(() => As("dean1").Terms.SetStatusAsync(new SetTermStatusRequest("2026-2027", TermSeason.Spring, TermStatus.Open, Reason: "geri aç")))); // dekan gerekçeyle de çıkaramaz

        // Yeni dönem: gerekçe zorunlu, aynı dönem iki kez açılmaz; dekan kendi arşivlediğini gerekçeyle çıkarır.
        Assert.Equal(400, await StatusOf(() => As("dean1").Terms.OpenAsync(new OpenTermRequest("2027-2028", TermSeason.Fall, " "))));
        Assert.Equal(400, await StatusOf(() => As("dean1").Terms.OpenAsync(new OpenTermRequest("2027-2029", TermSeason.Fall, "yeni yıl"))));
        var opened = await As("dean1").Terms.OpenAsync(new OpenTermRequest("2027-2028", TermSeason.Fall, "yeni yıl"));
        Assert.Equal(TermStatus.Open, opened.Single(t => t.AcademicYear == "2027-2028" && t.Season == TermSeason.Fall).Status);
        Assert.Equal(409, await StatusOf(() => As("dean1").Terms.OpenAsync(new OpenTermRequest("2027-2028", TermSeason.Fall, "tekrar"))));
        await As("dean1").Terms.SetStatusAsync(new SetTermStatusRequest("2027-2028", TermSeason.Fall, TermStatus.Archived));
        Assert.Equal(409, await StatusOf(() => As("dean1").Terms.SetStatusAsync(new SetTermStatusRequest("2027-2028", TermSeason.Fall, TermStatus.Closed))));
        var back = await As("dean1").Terms.SetStatusAsync(new SetTermStatusRequest("2027-2028", TermSeason.Fall, TermStatus.Closed, Reason: "yanlışlıkla"));
        Assert.Equal(TermStatus.Closed, back.Single(t => t.AcademicYear == "2027-2028" && t.Season == TermSeason.Fall).Status);
        Assert.NotEmpty(await As("dean1").Admin.GradingVersionsAsync());

        // Bölüm: dekan kendi fakültesinde tanımlar, başka fakültede ve fakülte tanımında yetkisi yok.
        var dean = As("dean1").Admin;
        await dean.SaveDepartmentAsync(null, new SaveDepartmentRequest(f1, "09", "YENİ BÖLÜM"));
        Assert.Equal(403, await StatusOf(() => As("dean1").Admin.SaveDepartmentAsync(null, new SaveDepartmentRequest(f2, "09", "X"))));
        Assert.Equal([f1], (await As("dean1").Admin.FacultiesAsync()).Select(f => f.Id));
        var newDept = (await As("dean1").Admin.FacultiesAsync()).Single().Departments.Single(d => d.Code == "09").Id;

        // Bölüm başkanı ataması: kendi fakültesindeki hocayı başkan yapar; başka fakülteyi ve dekan/admin hesaplarını göremez/değiştiremez.
        var users1 = await As("dean1").Admin.UsersAsync();
        Assert.DoesNotContain(users1, u => u.Id == users["i3"].Id || u.Role is UserRole.Admin or UserRole.Dean);
        await As("dean1").Admin.UpdateUserAsync(users["i2"].Id, new UpdateUserRequest("i2", UserRole.DepartmentHead, null, users["i2"].DepartmentId, true, AlsoInstructor: true));
        Assert.Equal(UserRole.DepartmentHead, (await NewDb().Users.FindAsync(users["i2"].Id))!.Role);
        Assert.Equal(403, await StatusOf(() => As("dean1").Admin.UpdateUserAsync(users["i3"].Id, new UpdateUserRequest("i3", UserRole.DepartmentHead, null, users["i3"].DepartmentId, true))));
        Assert.Equal(403, await StatusOf(() => As("dean1").Admin.UpdateUserAsync(users["i1"].Id, new UpdateUserRequest("i1", UserRole.Dean, f1, null, true))));
        Assert.Equal(403, await StatusOf(() => As("head1").Admin.UsersAsync()));
        Assert.NotEqual(0, newDept);
    }

    [Fact]
    public async Task Admin_does_department_head_work_but_cannot_enter_grades()
    {
        var d1 = users["i1"].DepartmentId!.Value;
        Assert.Equal([courses["i1"].Id], (await As("admin").Courses.ListAsync("2026-2027", d1)).Select(c => c.Id));
        Assert.All(await As("admin").Courses.InstructorsAsync(d1), x => Assert.NotEqual(users["i2"].Id, x.Id));
        // Dersi aktif/pasif yapma
        var added = await As("i1").Courses.CreateAsync(new CreateCourseRequest("3397", "PASİFLİK", "2026-2027"));
        await As("admin").Courses.SetActiveAsync(added.Id, new SetCourseActiveRequest(false, "Açılmadı"));
        // Sınav/not girişi yalnız dersin öğretim elemanında.
        Assert.Equal(403, await StatusOf(() => As("admin").Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Midterm, ExamFormat.MultipleChoice))));
        var exam = await SmallExam("i1", courses["i1"].Id);
        Assert.False((await As("admin").Exams.GetAsync(exam)).CanEdit);
        Assert.NotNull(await As("admin").Exams.ReportAsync(exam)); // görür
    }

    [Fact]
    public async Task Audit_log_is_filtered_by_search_person_action_date_and_term_on_the_server()
    {
        var c1 = courses["i1"];
        int old;
        using (var db = NewDb())
        {
            var past = new Course { Code = "330i1", Name = "Ders i1", AcademicYear = "2025-2026", Season = TermSeason.Spring, DepartmentId = c1.DepartmentId, InstructorId = c1.InstructorId };
            db.Courses.Add(past);
            await db.SaveChangesAsync();
            old = past.Id;
            AuditLog L(int course, string year, string user, string action, string subject, DateTime at) => new()
            {
                UserId = users["i1"].Id, UserName = user, Action = action, CourseId = course, CourseLabel = $"330i1 Ders i1 ({year})", Subject = subject,
                OldValue = "40", NewValue = "45", At = at, DepartmentId = c1.DepartmentId, FacultyId = users["i1"].FacultyId,
            };
            db.AuditLogs.AddRange(
                L(c1.Id, "2026-2027", "i1", "Soru puanı", "233301001 Ali Veli · Soru 2", new DateTime(2026, 11, 3, 10, 15, 0, DateTimeKind.Utc)),
                L(c1.Id, "2026-2027", "yardımcı", "Bonus", "233301002 Ayşe Kaya", new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc)),
                L(old, "2025-2026", "i1", "Soru puanı", "233301003 Can Er · Soru 1", new DateTime(2026, 3, 20, 14, 0, 0, DateTimeKind.Utc)));
            await db.SaveChangesAsync();
        }
        Assert.Empty(await As("head1").Audit.ListAsync(null)); // bölüm başkanı öğrenci düzeyindeki kayıtları (ad, numara, puan) görmez
        var a = As("admin").Audit;
        Assert.Equal(2, (await a.ListAsync(c1.Id)).Count); // ders sayfası yalnız o dersin kaydı
        Assert.Equal("233301002 Ayşe Kaya", Assert.Single(await a.ListAsync(null, new AuditFilter(Search: "AYŞE"))).Subject);
        Assert.Equal(2, (await a.ListAsync(null, new AuditFilter(User: "i1"))).Count);
        Assert.Single(await a.ListAsync(null, new AuditFilter(Action: "Bonus")));
        Assert.Single(await a.ListAsync(null, new AuditFilter(From: new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), To: new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc))));
        Assert.Equal("233301003 Can Er · Soru 1", Assert.Single(await a.ListAsync(null, new AuditFilter(AcademicYear: "2025-2026", Season: TermSeason.Spring))).Subject);
        var facets = await a.FacetsAsync(c1.Id);
        Assert.Equal(["i1", "yardımcı"], facets.Users);
        Assert.Equal(["Bonus", "Soru puanı"], facets.Actions);
        Assert.Equal(["2026-2027"], facets.Years);
    }

    [Fact]
    public async Task Kabul_7_archived_term_is_not_affected_by_new_grading_settings()
    {
        var oldCourse = courses["i1"].Id;
        await CompletedExam(oldCourse, ExamType.Midterm);
        await CompletedExam(oldCourse, ExamType.Final);
        var before = (await As("i1").Courses.TermEvaluationAsync(oldCourse)).Rows.Select(x => x.Letter).ToList();
        await As("admin").Terms.SetStatusAsync(new SetTermStatusRequest("2026-2027", TermSeason.Fall, TermStatus.Archived));
        var g = await As("admin").Admin.GradingAsync();
        var stricter = g with { Scale = g.Scale.Select(b => b.Min > 0 ? b with { Min = Math.Min(100, b.Min + 5) } : b).ToList() };
        await As("dean1").Admin.SaveGradingAsync(stricter);
        Assert.Equal(before, (await As("i1").Courses.TermEvaluationAsync(oldCourse)).Rows.Select(x => x.Letter).ToList());
    }

    [Fact]
    public async Task Grading_versions_apply_only_from_their_effective_term_and_keep_history()
    {
        var oldCourse = courses["i1"].Id;
        await CompletedExam(oldCourse, ExamType.Midterm);
        await CompletedExam(oldCourse, ExamType.Final);
        var before = (await As("i1").Courses.TermEvaluationAsync(oldCourse)).Rows.Select(x => x.Letter).ToList();
        var g = await As("admin").Admin.GradingAsync();
        var harsh = g with { Scale = [new LetterGrades.Band("AA", 100), new LetterGrades.Band("FF", 0)], EffectiveYear = "2030-2031", EffectiveSeason = TermSeason.Fall };
        await As("admin").Admin.SaveGradingAsync(harsh);
        Assert.Equal(before, (await As("i1").Courses.TermEvaluationAsync(oldCourse)).Rows.Select(x => x.Letter).ToList()); // ileri tarihli sürüm açık dönemi etkilemez
        using var db = NewDb();
        Assert.Equal(2, db.GradingSettings.Count(x => x.FacultyId == null)); // eski sürüm silinmedi
        await As("admin").Admin.SaveGradingAsync(harsh with { PassThreshold = 60 }); // aynı dönem: sürüm güncellenir, çoğalmaz
        Assert.Equal(2, db.GradingSettings.Count(x => x.FacultyId == null));

        var rules = db.GradingSettings.AsNoTracking().ToList();
        Assert.Equal(g.PassThreshold, TermService.Pick(rules, null, "2029-2030", TermSeason.Spring).PassThreshold);
        Assert.Equal(60, TermService.Pick(rules, null, "2030-2031", TermSeason.Fall).PassThreshold);
        Assert.Equal(60, TermService.Pick(rules, null, "2030-2031", TermSeason.Spring).PassThreshold); // sonraki dönemler de yeni sürümü kullanır
    }

    [Fact]
    public async Task Closed_term_is_read_only_freezes_grading_and_archive_is_final()
    {
        var id = courses["i1"].Id;
        var exam = await CompletedExam(id, ExamType.Midterm);
        await CompletedExam(id, ExamType.Final);
        var term = new SetTermStatusRequest("2026-2027", TermSeason.Fall, TermStatus.Closed);
        Assert.Equal(403, await StatusOf(() => As("head1").Terms.SetStatusAsync(term))); // dönemi dekanlık ve admin yönetir
        var list = await As("admin").Terms.SetStatusAsync(term);
        Assert.NotNull(list.Single(t => t.AcademicYear == "2026-2027" && t.Season == TermSeason.Fall).GradingSnapshot);

        var i1 = As("i1");
        Assert.False((await i1.Courses.GetAsync(id)).Course.CanEdit);
        Assert.False((await i1.Exams.GetAsync(exam)).CanEdit);
        Assert.Equal(403, await StatusOf(() => i1.Courses.CreateExamAsync(id, new CreateExamRequest(ExamType.Makeup, ExamFormat.MultipleChoice))));
        Assert.Equal(403, await StatusOf(() => i1.Courses.AddOutcomeAsync(id, new CreateOutcomeRequest("x"))));
        Assert.Equal(403, await StatusOf(() => As("head1").Courses.AssignCoInstructorAsync(id, new AssignCoInstructorRequest(null))));
        Assert.Equal(403, await StatusOf(() => As("i1").Courses.CreateAsync(new CreateCourseRequest("3399", "YENİ", "2026-2027"))));
        await As("i1").Courses.CreateAsync(new CreateCourseRequest("3399", "YENİ", "2026-2027", TermSeason.Spring)); // bahar açık

        // Kapalı dönemde kural donuk; yeniden açılınca güncel kurala döner.
        var frozen = (await As("i1").Courses.TermEvaluationAsync(id)).Rows.Select(r => r.Letter).ToList();
        var frozenScale = (await As("i1").Exams.GetAsync(exam)).LetterScale; // not düzenlemedeki harf sütununun ölçeği
        var g = await As("admin").Admin.GradingAsync();
        await As("admin").Admin.SaveGradingAsync(g with { Scale = [new LetterGrades.Band("AA", 1), new LetterGrades.Band("FF", 0)] });
        Assert.Equal(frozen, (await As("i1").Courses.TermEvaluationAsync(id)).Rows.Select(r => r.Letter).ToList());
        Assert.Equal(frozenScale, (await As("i1").Exams.GetAsync(exam)).LetterScale);
        await As("admin").Terms.SetStatusAsync(term with { Status = TermStatus.Open });
        var live = (await As("i1").Courses.TermEvaluationAsync(id)).Rows.Select(r => r.Letter).ToList();
        Assert.NotEqual(frozen, live);
        Assert.Contains("AA", live);
        Assert.Equal(new[] { ("AA", 1m), ("FF", 0m) }, (await As("i1").Exams.GetAsync(exam)).LetterScale!.Select(b => (b.Letter, b.Min)));

        await As("admin").Terms.SetStatusAsync(term with { Status = TermStatus.Archived });
        Assert.Equal(409, await StatusOf(() => As("admin").Terms.SetStatusAsync(term with { Status = TermStatus.Open })));
        // Yanlışlıkla arşivlendiyse admin gerekçeyle arşivden çıkarır (önce kapalıya: kural donuk kalır), sonra açar.
        await As("admin").Terms.SetStatusAsync(term with { Status = TermStatus.Closed, Reason = "Yanlışlıkla arşivlendi" });
        Assert.False((await As("i1").Courses.GetAsync(id)).Course.CanEdit);
        await As("admin").Terms.SetStatusAsync(term with { Status = TermStatus.Open });
        Assert.True((await As("i1").Courses.GetAsync(id)).Course.CanEdit);
        Assert.Contains(await As("admin").Audit.ListAsync(null), a => a.NewValue == "Kapalı" && a.OldValue == "Arşiv" && a.Reason == "Yanlışlıkla arşivlendi");
        Assert.Contains(await As("admin").Audit.ListAsync(null), a => a.Action == "Dönem durumu değişti" && a.NewValue == "Arşiv");
    }

    [Fact]
    public async Task Absent_student_keeps_a_reason_until_answers_are_entered_or_marked_failed()
    {
        var i1 = As("i1");
        var exam = await i1.Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Midterm, ExamFormat.MultipleChoice));
        await i1.Exams.UploadAsync(exam.Id,
            new[] { new UploadedOptic("a.txt", Text($"{"CEVAP ANAHTARI",-24}AB\n{"ALI",-13}V{"233301001",-9} AB\n"), "A") },
            new[] { new UploadedFile("l.xlsx", ClassList(("233301001", "Ali"), ("233301002", "Veli"))) });
        var veli = (await i1.Exams.MatchingAsync(exam.Id)).Single(r => r.StudentNo == "233301002").StudentId;

        var rows = await i1.Exams.ManualEntryAsync(exam.Id, veli, new ManualEntryRequest(null, null, false, AbsenceReason: " Mazeretli "));
        Assert.Equal("Mazeretli", rows.Single(r => r.StudentId == veli).AbsenceReason);
        var report = await i1.Exams.ReportAsync(exam.Id); // raporda girmeyenler nedenleriyle listelenir
        Assert.Equal((veli, "Mazeretli"), (report.Absent!.Single().StudentId, report.Absent!.Single().Reason));
        Assert.True(report.Students.Single().FromOptic);
        Assert.Equal(400, await StatusOf(() => i1.Exams.ManualEntryAsync(exam.Id, veli, new ManualEntryRequest(null, null, false, AbsenceReason: new string('x', 201)))));
        rows = await i1.Exams.ManualEntryAsync(exam.Id, veli, new ManualEntryRequest(null, null, true, AbsenceReason: "Mazeretli"));
        Assert.Equal((true, (string?)null), (rows.Single(r => r.StudentId == veli).MarkedFailed, rows.Single(r => r.StudentId == veli).AbsenceReason));
        report = await i1.Exams.ReportAsync(exam.Id);
        Assert.Empty(report.Absent!);
        Assert.True(report.Students.Single(s => s.StudentId == veli).MarkedFailed);
        rows = await i1.Exams.ManualEntryAsync(exam.Id, veli, new ManualEntryRequest("A", "A ", false, AbsenceReason: "İmza eksik"));
        Assert.Null(rows.Single(r => r.StudentId == veli).AbsenceReason); // cevabı girilen öğrenci sınava girmiş sayılır

        var log = await i1.Audit.ListAsync(courses["i1"].Id);
        Assert.Contains(log, a => a.Action == "Sınava girmeme nedeni" && a.NewValue == "Girmedi (Mazeretli)");
    }

    [Fact]
    public async Task Matching_flags_name_mismatch_and_midterm_attendees_missing_from_final_without_blocking()
    {
        var c = courses["i1"];
        var midId = await CompletedExam(c.Id, ExamType.Midterm);
        var i1 = As("i1"); // oturum, yardımcı sınavlar kurulduktan sonra alınır // vizeye 001, 002, 003 girdi; 004 girmedi
        var fin = await i1.Courses.CreateExamAsync(c.Id, new CreateExamRequest(ExamType.Final, ExamFormat.MultipleChoice));
        await i1.Exams.UploadAsync(fin.Id,
            new[] { new UploadedOptic("f.txt", Text($"{"CEVAP ANAHTARI",-24}AB\n{"ALI",-13}F{"233301001",-9} AB\n{"ZEYNEP",-13}F{"233301003",-9} AB\n"), "A") },
            new[] { new UploadedFile("l.xlsx", ClassList(("233301001", "Ali"), ("233301002", "Veli"), ("233301003", "Ayşe"), ("233301004", "Can"))) });

        var rows = await i1.Exams.MatchingAsync(fin.Id);
        Assert.Equal(["233301002"], rows.Where(r => r.PriorAttended).Select(r => r.StudentNo)); // 004 vizeye girmedi, 001/003 finale girdi
        Assert.Equal(["233301003"], rows.Where(r => r.Warning != null).Select(r => r.StudentNo)); // ZEYNEP ≠ Ayşe
        var veli = rows.Single(r => r.StudentNo == "233301002").StudentId;
        rows = await i1.Exams.ManualEntryAsync(fin.Id, veli, new ManualEntryRequest(null, null, false, AbsenceReason: "Mazeretli"));
        Assert.DoesNotContain(rows, r => r.PriorAttended); // neden yazılınca uyarı kalkar
        await i1.Exams.AdvanceAsync(fin.Id, 4); // uyarı engellemez

        var mid = await i1.Exams.MatchingAsync(midId);
        Assert.DoesNotContain(mid, r => r.PriorAttended); // vizede kontrol yok
    }

    [Fact]
    public async Task Student_number_name_and_booklet_can_be_corrected_afterwards()
    {
        var i1 = As("i1");
        var exam = await i1.Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Midterm, ExamFormat.MultipleChoice));
        await i1.Exams.UploadAsync(exam.Id,
            new[] { new UploadedOptic("a.txt", Text($"{"CEVAP ANAHTARI",-24}AB\n{"ALI",-13}V{"233301001",-9} AB\n"), "A") },
            new[] { new UploadedFile("l.xlsx", ClassList(("233301001", "Ali"), ("233301002", "Veli"))) });
        var ali = (await i1.Exams.MatchingAsync(exam.Id)).Single(r => r.StudentNo == "233301001").StudentId;

        Assert.Equal(400, await StatusOf(() => i1.Exams.UpdateStudentInfoAsync(exam.Id, ali, new StudentInfoRequest("233301002", "Ali"))));
        Assert.Equal(400, await StatusOf(() => i1.Exams.UpdateStudentInfoAsync(exam.Id, ali, new StudentInfoRequest("233301001", "Ali", "Z"))));
        var rows = await i1.Exams.UpdateStudentInfoAsync(exam.Id, ali, new StudentInfoRequest(" 233301009 ", " Ali Yılmaz "));
        Assert.Equal(("233301009", "Ali Yılmaz"), (rows.Single(r => r.StudentId == ali).StudentNo, rows.Single(r => r.StudentId == ali).FullName));
        Assert.Contains(await i1.Audit.ListAsync(courses["i1"].Id), a => a.Action == "Öğrenci bilgisi düzeltildi" && a.NewValue!.StartsWith("233301009 Ali Yılmaz"));
    }

    [Fact]
    public async Task Reuploading_only_the_optic_keeps_the_saved_class_list()
    {
        var i1 = As("i1");
        var exam = await i1.Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Midterm, ExamFormat.MultipleChoice));
        await i1.Exams.UploadAsync(exam.Id,
            new[] { new UploadedOptic("a.txt", Text($"{"CEVAP ANAHTARI",-24}AB\n{"ALI",-13}V{"233301001",-9} AB\n"), "A") },
            new[] { new UploadedFile("l.xlsx", ClassList(("233301001", "Ali"), ("233301002", "Veli"))) });
        // Liste verilmeden yalnız optik yenilenir: iki öğrenci de kalır, Ali'nin cevabı yeni optikten gelir.
        await i1.Exams.UploadAsync(exam.Id,
            new[] { new UploadedOptic("b.txt", Text($"{"CEVAP ANAHTARI",-24}AB\n{"ALI",-13}V{"233301001",-9} BA\n"), "A") },
            Array.Empty<UploadedFile>());
        var rows = await i1.Exams.MatchingAsync(exam.Id);
        Assert.Equal(2, rows.Count);
        Assert.Contains(rows, r => r.StudentNo == "233301002" && r.Status == MatchStatus.OnlyInList);
    }

    [Fact]
    public async Task Open_ended_scores_can_come_from_excel_but_multiple_choice_has_no_score_sheet()
    {
        var i1 = As("i1");
        var mc = await i1.Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Final, ExamFormat.MultipleChoice));
        Assert.Equal(400, await StatusOf(() => i1.Exams.QuestionScoresTemplateAsync(mc.Id)));
        var exam = await i1.Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Midterm, ExamFormat.OpenEnded));
        await i1.Exams.UploadAsync(exam.Id, Array.Empty<UploadedOptic>(), new[] { new UploadedFile("l.xlsx", ClassList(("233301001", "Ali"))) });
        await i1.Exams.SaveQuestionsAsync(exam.Id, new SaveQuestionsRequest(100, [40, 60]));
        using var wb = new XLWorkbook(new MemoryStream(await i1.Exams.QuestionScoresTemplateAsync(exam.Id)));
        var ws = wb.Worksheets.First();
        ws.Cell(2, 3).Value = 40; ws.Cell(2, 4).Value = 61;
        var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        Assert.Equal(400, await StatusOf(() => i1.Exams.QuestionScoresExcelAsync(exam.Id, ms, "p.xlsx"))); // 61 > 60: hiçbir şey yazılmaz
        Assert.Empty(Assert.Single(await i1.Exams.StudentsAsync(exam.Id)).QuestionScores);
        ws.Cell(2, 4).Value = 50;
        ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        await i1.Exams.QuestionScoresExcelAsync(exam.Id, ms, "p.xlsx");
        Assert.Equal(90m, Assert.Single(await i1.Exams.StudentsAsync(exam.Id)).RawScore);
    }

    [Fact]
    public async Task Grade_change_after_results_are_final_needs_reason_and_is_audited_in_scope()
    {
        var i1 = As("i1");
        var course = courses["i1"].Id;
        var exam = await i1.Courses.CreateExamAsync(course, new CreateExamRequest(ExamType.Midterm, ExamFormat.MultipleChoice));
        await i1.Exams.UploadAsync(exam.Id,
            new[] { new UploadedOptic("a.txt", Text($"{"CEVAP ANAHTARI",-24}AB\n{"ALI",-13}V{"233301001",-9} AB\n"), "A") },
            new[] { new UploadedFile("l.xlsx", ClassList(("233301001", "Ali"))) });
        var ali = Assert.Single(await i1.Exams.StudentsAsync(exam.Id)).Id;

        // Kesinleşmeden önce gerekçe istenmez; değişiklik yine de kaydedilir.
        await i1.Exams.UpdateScoresAsync(exam.Id, new List<StudentScoreUpdate> { new(ali, null, 5) });
        await i1.Exams.SaveQuestionOutcomesAsync(exam.Id, new SaveQuestionOutcomesRequest(new List<QuestionOutcomeDto>()));
        Assert.NotNull((await i1.Exams.GetAsync(exam.Id)).FinalizedAt);

        // Kesinleştikten sonra gerekçesiz not değişikliği reddedilir, gerekçeyle kabul edilir ve eski/yeni değerle kaydedilir.
        var noReason = await Assert.ThrowsAsync<AppException>(() => As("i1").Exams.UpdateScoresAsync(exam.Id, new List<StudentScoreUpdate> { new(ali, 80, 5) }));
        Assert.Equal(400, noReason.Status);
        await Assert.ThrowsAsync<AppException>(() => As("i1").Exams.BonusAsync(exam.Id, new BonusRequest(new List<int> { ali }, 10)));
        await As("i1").Exams.UpdateScoresAsync(exam.Id, new List<StudentScoreUpdate> { new(ali, 80, 5, "İtiraz üzerine 2. soru yeniden okundu") });
        await As("i1").Exams.UpdateScoresAsync(exam.Id, new List<StudentScoreUpdate> { new(ali, 80, 5) }); // değişiklik yoksa gerekçe gerekmez

        var log = await As("i1").Audit.ListAsync(course);
        var change = Assert.Single(log, a => a.Action == "Puan düzeltme");
        Assert.Equal(("233301001 Ali", "—", "80", "İtiraz üzerine 2. soru yeniden okundu", "Vize", "i1"),
            (change.Subject, change.OldValue, change.NewValue, change.Reason, change.Exam, change.UserName));
        Assert.Contains(log, a => a.Action == "Bonus" && a.OldValue == "0" && a.NewValue == "5" && a.Reason is null);
        Assert.Contains(log, a => a.Action == "Sonuçlar kesinleşti");

        // Kapsam: bölüm başkanı ve dekan görür; başka bölümün hocası dersin kaydını göremez, kapsam listesini hiç göremez.
        foreach (var who in new[] { "head1", "dean1" }) // yönetici kapsamı görür ama öğrenci/puan düzeyindeki kayıtlar kendisine kapalıdır
        {
            var seen = await As(who).Audit.ListAsync(null);
            Assert.Contains(seen, a => a.Action == "Sonuçlar kesinleşti");
            Assert.DoesNotContain(seen, a => a.Action is "Puan düzeltme" or "Bonus");
            Assert.DoesNotContain(await As(who).Audit.ListAsync(course), a => a.Action == "Puan düzeltme");
        }
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => As("i2").Audit.ListAsync(course))).Status);
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => As("i1").Audit.ListAsync(null))).Status);

        // Reddedilen işlem kayda geçmez (kayıt işlemle aynı SaveChanges'te yazılır).
        await Assert.ThrowsAsync<AppException>(() => As("i1").Courses.AddAssistantAsync(course, new AddAssistantRequest(users["i2"].Id)));
        Assert.DoesNotContain(await As("i1").Audit.ListAsync(course), a => a.Action == "Yardımcı atandı");
    }

    [Fact]
    public async Task Forgot_password_is_approved_by_department_head_and_new_password_works()
    {
        await As(null).Accounts.ForgotPasswordAsync(new ForgotPasswordRequest("i1@x.edu.tr", "YeniSifre1"));
        var missing = await Assert.ThrowsAsync<AppException>(() => As(null).Accounts.ForgotPasswordAsync(new ForgotPasswordRequest("yok@x.edu.tr", "YeniSifre1")));
        Assert.Equal(StatusCodes.Status404NotFound, missing.Status); // kayıtlı hesap yok: kullanıcı uyarılır

        Assert.Equal(403, await StatusOf(() => As("dean1").Accounts.ResetsAsync(ResetStatus.Pending))); // öğretim elemanının talebini dekan değil bölüm başkanı görür
        var pending = Assert.Single(await As("head1").Accounts.ResetsAsync(ResetStatus.Pending));
        Assert.Equal("i1@x.edu.tr", pending.Email);

        // Onaydan önce eski şifre geçerli, yenisi değil.
        await As(null).Accounts.LoginAsync(new LoginRequest("i1@x.edu.tr", Password));
        await Assert.ThrowsAsync<AppException>(() => As(null).Accounts.LoginAsync(new LoginRequest("i1@x.edu.tr", "YeniSifre1")));

        await As("head1").Accounts.ResolveAsync(pending.Id, approve: true);

        var login = await As(null).Accounts.LoginAsync(new LoginRequest("i1@x.edu.tr", "YeniSifre1"));
        Assert.Equal(UserRole.Instructor, login.User.Role);
        await Assert.ThrowsAsync<AppException>(() => As(null).Accounts.LoginAsync(new LoginRequest("i1@x.edu.tr", Password)));
        var done = Assert.Single(await As("head1").Accounts.ResetsAsync(ResetStatus.Approved));
        Assert.Equal("head1", done.ResolvedBy);
    }

    [Fact]
    public async Task New_account_gets_emailed_temporary_password_and_must_change_it_first()
    {
        // Bölüm başkanı rol/bölüm ne gönderirse göndersin yalnız kendi bölümüne öğretim elemanı açar.
        var created = await As("head1").Admin.CreateUserAsync(new CreateUserRequest("Yeni@X.edu.tr", "Yeni Hoca", UserRole.Admin, null, users["i3"].DepartmentId));
        Assert.Equal((UserRole.Instructor, users["head1"].DepartmentId), (created.Role, created.DepartmentId));
        Assert.True(created.MustChangePassword);
        await Assert.ThrowsAsync<AppException>(() => As("i1").Admin.CreateUserAsync(new CreateUserRequest("b@x.edu.tr", "B", UserRole.Instructor, null, null)));

        var (to, body) = Assert.Single(mail.Sent);
        Assert.Equal("yeni@x.edu.tr", to);
        var temp = body.Split("Geçici şifre: ")[1].Split('\n')[0];
        var login = await As(null).Accounts.LoginAsync(new LoginRequest("yeni@x.edu.tr", temp));
        Assert.True(login.User.MustChangePassword);

        users["yeni"] = new User { Id = created.Id };
        var blocked = await Assert.ThrowsAsync<AppException>(() => As("yeni").Courses.ListAsync(null));
        Assert.Equal(StatusCodes.Status403Forbidden, blocked.Status); // şifre değişmeden sistem kullanılamaz
        await Assert.ThrowsAsync<AppException>(() => As("yeni").Accounts.ChangePasswordAsync(new ChangePasswordRequest(temp, "kisa")));
        await As("yeni").Accounts.ChangePasswordAsync(new ChangePasswordRequest(temp, "KendiSifrem1"));
        Assert.False((await As("yeni").Accounts.MeAsync()).MustChangePassword);
        await As("yeni").Courses.ListAsync(null);
    }

    [Fact]
    public async Task Reset_link_sets_new_password_once()
    {
        await As(null).Accounts.SendResetLinkAsync(new ResetLinkRequest("i1@x.edu.tr"));
        var token = Uri.UnescapeDataString(Assert.Single(mail.Sent).Body.Split("token=")[1].Split('\n')[0]);

        await Assert.ThrowsAsync<AppException>(() => As(null).Accounts.ResetWithTokenAsync(new ResetPasswordRequest(token[..^2] + "xx", "LinkSifre1")));
        await As(null).Accounts.ResetWithTokenAsync(new ResetPasswordRequest(token, "LinkSifre1"));
        await As(null).Accounts.LoginAsync(new LoginRequest("i1@x.edu.tr", "LinkSifre1"));
        var reused = await Assert.ThrowsAsync<AppException>(() => As(null).Accounts.ResetWithTokenAsync(new ResetPasswordRequest(token, "BaskaSifre2")));
        Assert.Equal(StatusCodes.Status400BadRequest, reused.Status); // şifre değişti: bağlantı tek kullanımlık
    }

    [Fact]
    public async Task Department_heads_request_goes_to_admin_only_and_dean_and_instructor_cannot_list_requests()
    {
        await As(null).Accounts.ForgotPasswordAsync(new ForgotPasswordRequest("head1@x.edu.tr", "BaskanYeni1"));
        Assert.Empty(await As("head1").Accounts.ResetsAsync(ResetStatus.Pending));
        Assert.Equal(403, await StatusOf(() => As("dean1").Accounts.ResetsAsync(ResetStatus.Pending)));
        Assert.Single(await As("admin").Accounts.ResetsAsync(ResetStatus.Pending));
        var ex = await Assert.ThrowsAsync<AppException>(() => As("i1").Accounts.ResetsAsync(ResetStatus.Pending));
        Assert.Equal(StatusCodes.Status403Forbidden, ex.Status);
    }

    [Fact]
    public async Task Exam_document_is_replaced_readable_in_scope_and_editable_only_by_instructor()
    {
        var exam = await As("i1").Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Midterm, ExamFormat.OpenEnded));
        await Assert.ThrowsAsync<AppException>(() => As("i1").Exams.SaveDocumentAsync(exam.Id, new UploadedFile("sorular.exe", Text("x"))));
        await As("i1").Exams.SaveDocumentAsync(exam.Id, new UploadedFile("eski.pdf", Text("1")));
        await As("i1").Exams.SaveDocumentAsync(exam.Id, new UploadedFile("sorular.pdf", Text("%PDF")));
        Assert.Equal("sorular.pdf", (await As("i1").Exams.GetAsync(exam.Id)).DocumentName);

        await Share(exam.Id); // bölüm başkanı analizi, gönderilince görür
        var doc = await As("head1").Exams.DocumentAsync(exam.Id);
        Assert.Equal("application/pdf", doc.ContentType);
        Assert.Equal("%PDF", Encoding.UTF8.GetString(doc.Data));
        var ex = await Assert.ThrowsAsync<AppException>(() => As("head1").Exams.SaveDocumentAsync(exam.Id, new UploadedFile("x.pdf", Text("y"))));
        Assert.Equal(StatusCodes.Status403Forbidden, ex.Status);

        await As("i1").Exams.DeleteDocumentAsync(exam.Id);
        Assert.Null((await As("i1").Exams.GetAsync(exam.Id)).DocumentName);
    }

    [Fact]
    public async Task Ai_outcome_suggestions_map_outcome_numbers_drop_invalid_and_save_nothing()
    {
        var exam = await As("i1").Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Midterm, ExamFormat.OpenEnded));
        await As("i1").Exams.SaveQuestionsAsync(exam.Id, new SaveQuestionsRequest(100, new List<decimal> { 50, 50 }));
        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() => As("i1").Exams.SuggestOutcomesAsync(exam.Id, "A"))).Status); // doküman yok
        await As("i1").Exams.SaveDocumentAsync(exam.Id, new UploadedFile("sorular.pdf", Text("%PDF")));
        ai.Next = [new(1, 2, 1, " Döngü yazdırıyor. "), new(2, 9, 0, "olmayan ÖÇ"), new(7, 1, 0, "olmayan soru"), new(1, 1, 0, "tekrar")];

        var r = await As("i1").Exams.SuggestOutcomesAsync(exam.Id, "a");
        var outcomes = (await As("i1").Courses.GetAsync(courses["i1"].Id)).Outcomes;
        // İki tur aynı: birincil + ikincil işaretlenir, belirsiz yok; önerilemeyen soru uyarıya düşer.
        Assert.Equal(new[] { ("A", 1, outcomes[0].Id), ("A", 1, outcomes[1].Id) }, r.Links.Select(l => (l.Booklet, l.QuestionNo, l.LearningOutcomeId)).OrderBy(x => x.Item3));
        Assert.Empty(r.Uncertain);
        Assert.Equal((1, "Döngü yazdırıyor."), (Assert.Single(r.Notes).QuestionNo, r.Notes[0].Reason));
        Assert.Contains(r.Warnings, w => w.Contains("önerilemedi: 2"));
        Assert.Equal("sahte-model", r.Model);
        Assert.Equal(new[] { 1, 2 }, ai.LastQuestions);
        Assert.Equal("application/pdf", ai.LastContentType);
        Assert.Empty((await As("i1").Exams.GetAsync(exam.Id)).QuestionOutcomes);
        Assert.Contains(await As("i1").Audit.ListAsync(courses["i1"].Id), a => a.Action == "Yapay zekâ ÖÇ önerisi" && a.NewValue!.StartsWith("sahte-model"));
        await Share(exam.Id); // bölüm başkanı analizi, gönderilince görür
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => As("head1").Exams.SuggestOutcomesAsync(exam.Id, "A"))).Status);
    }

    [Fact]
    public async Task Ai_outcome_suggestions_warn_when_word_paper_has_unsendable_image()
    {
        var exam = await As("i1").Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Midterm, ExamFormat.OpenEnded));
        await As("i1").Exams.SaveQuestionsAsync(exam.Id, new SaveQuestionsRequest(100, new List<decimal> { 100 }));
        var docx = PaperPartsTests.Docx(main =>
        [
            new DocumentFormat.OpenXml.Wordprocessing.Paragraph(new DocumentFormat.OpenXml.Wordprocessing.Run(new DocumentFormat.OpenXml.Wordprocessing.Text("1) Şekli yorumlayınız."))),
            PaperPartsTests.Picture(main, DocumentFormat.OpenXml.Packaging.ImagePartType.Gif, Encoding.ASCII.GetBytes("GIF89a")),
        ]);
        await As("i1").Exams.SaveDocumentAsync(exam.Id, new UploadedFile("sorular.docx", new MemoryStream(docx)));
        ai.Next = [new(1, 1, 0, "gerekçe")];

        var r = await As("i1").Exams.SuggestOutcomesAsync(exam.Id, "A");
        Assert.Contains(r.Warnings, w => w.Contains("1 görsel ya da grafik yapay zekaya gönderilemedi"));

        // Cevap anahtarı okumada da aynı uyarı notların başında görünür.
        ai.NextKey = [new(1, "B", "")];
        var key = await As("i1").Exams.ReadAnswerKeyAsync(exam.Id, "A", 1);
        Assert.Equal(["B"], key.Answers);
        Assert.Contains("1 görsel ya da grafik yapay zekaya gönderilemedi", key.Notes[0]);
    }

    [Fact]
    public async Task Ai_answer_key_reading_keeps_only_valid_letters_reports_unread_and_saves_nothing()
    {
        var exam = await As("i1").Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Midterm, ExamFormat.MultipleChoice));
        await As("i1").Exams.SaveDocumentAsync(exam.Id, new UploadedFile("sorular.pdf", Text("%PDF")));
        ai.NextKey = [new(1, " b ", ""), new(2, "ca", "iki doğru şık"), new(3, "X", ""), new(4, "", "işaret okunamıyor"), new(9, "A", "")];

        var r = await As("i1").Exams.ReadAnswerKeyAsync(exam.Id, "a", 5);
        Assert.Equal(new[] { "B", "AC", "", "", "" }, r.Answers);
        Assert.Equal(new[] { "Soru 2: iki doğru şık", "Soru 3: geçersiz cevap (X)", "Soru 4: işaret okunamıyor", "Soru 5: anahtar bulunamadı" }, r.Notes);
        Assert.Equal(("sahte-model", "A", "A", 5), (r.Model, r.Booklet, ai.LastBooklet, ai.LastCount));
        Assert.Empty((await As("i1").Exams.GetAsync(exam.Id)).AnswerKeys);
        Assert.Contains(await As("i1").Audit.ListAsync(courses["i1"].Id), a => a.Action == "Yapay zekâ cevap anahtarı okuma" && a.NewValue == "sahte-model: 2/5 soru · token: giriş 100, çıkış 20, düşünme 5, toplam 125");
        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() => As("i1").Exams.ReadAnswerKeyAsync(exam.Id, "A", 0))).Status);
        await Share(exam.Id); // bölüm başkanı analizi, gönderilince görür
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => As("head1").Exams.ReadAnswerKeyAsync(exam.Id, "A", 5))).Status);
    }

    [Fact]
    public async Task Ai_outcome_prompt_gets_instructor_approved_examples_from_completed_exams_of_same_course()
    {
        var i1 = As("i1");
        var outcomes = (await i1.Courses.GetAsync(courses["i1"].Id)).Outcomes;
        async Task<int> Exam(ExamType t)
        {
            var exam = await As("i1").Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(t, ExamFormat.OpenEnded));
            await As("i1").Exams.SaveQuestionsAsync(exam.Id, new SaveQuestionsRequest(100, new List<decimal> { 50, 50 }));
            await As("i1").Exams.SaveDocumentAsync(exam.Id, new UploadedFile("sorular.pdf", Text("%PDF")));
            return exam.Id;
        }
        var vize = await Exam(ExamType.Midterm);
        ai.Next = [new(1, 1, 0, "g", "Döngü ile dizi toplamı"), new(2, 1, 0, "g", "Özyineleme tanımı")];
        await As("i1").Exams.SuggestOutcomesAsync(vize, "A");
        Assert.Empty(ai.LastExamples); // henüz onaylı örnek yok
        // Hoca: soru 1 -> ÖÇ2 (öneriyi değiştirdi), soru 2 -> bağlamadı. Kaydetmek sınavı tamamlar.
        await As("i1").Exams.SaveQuestionOutcomesAsync(vize, new SaveQuestionOutcomesRequest(new List<QuestionOutcomeDto> { new("A", 1, outcomes[1].Id) }));

        var final = await Exam(ExamType.Final);
        await As("i1").Exams.SuggestOutcomesAsync(final, "A");
        Assert.Equal(new[] { "- \"Döngü ile dizi toplamı\" -> ÖÇ2" }, ai.LastExamples); // hocanın kararı, yapay zekânınki değil

        // Aynı kitapçığa yeniden öneri: eski öneri satırlarının yerine geçer.
        await As("i1").Exams.SuggestOutcomesAsync(final, "A");
        Assert.Equal(2, await As("i1").Db.AiQuestionSuggestions.CountAsync(s => s.ExamId == final));
    }

    [Fact]
    public async Task Ai_agreement_compares_last_suggestion_with_instructor_mapping_on_completed_exams()
    {
        var outcomes = (await As("i1").Courses.GetAsync(courses["i1"].Id)).Outcomes; // ÖÇ1, ÖÇ2
        var exam = await As("i1").Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Midterm, ExamFormat.OpenEnded));
        await As("i1").Exams.SaveQuestionsAsync(exam.Id, new SaveQuestionsRequest(100, new List<decimal> { 50, 50 }));
        await As("i1").Exams.SaveDocumentAsync(exam.Id, new UploadedFile("sorular.pdf", Text("%PDF")));
        ai.Next = [new(1, 1, 2, "g", "s1"), new(2, 1, 0, "g", "s2")]; // S1 -> ÖÇ1 (+ÖÇ2), S2 -> ÖÇ1
        await As("i1").Exams.SuggestOutcomesAsync(exam.Id, "A");
        Assert.Empty((await As("i1").Courses.AiAgreementAsync(courses["i1"].Id)).Exams); // tamamlanmadı: hoca kararı yok

        // Hoca: S1 -> ÖÇ1, S2 -> ÖÇ2.
        await As("i1").Exams.SaveQuestionOutcomesAsync(exam.Id, new SaveQuestionOutcomesRequest(new List<QuestionOutcomeDto>
        {
            new("A", 1, outcomes[0].Id), new("A", 2, outcomes[1].Id),
        }));
        await Share(exam.Id); // bölüm başkanı analizi, gönderilince görür
        var r = await As("dean1").Courses.AiAgreementAsync(courses["i1"].Id); // dekan de görür
        // Birincil isabet 1/2 (S1), tam eşleşme 0/2; soru×ÖÇ kararları (yz, hoca): (E,E) (E,H) (E,H) (H,E) -> κ = −0,5
        Assert.Equal((2, 1, 0, -0.5m), (r.Total.Questions, r.Total.PrimaryHits, r.Total.ExactMatches, r.Total.Kappa!.Value));
        Assert.Equal((exam.Id, ExamType.Midterm), (Assert.Single(r.Exams).ExamId!.Value, r.Exams[0].Type!.Value));
        Assert.Equal(new[] { "sahte-model" }, r.Models);
    }

    [Fact]
    public async Task Ai_outcome_matching_marks_only_agreed_pairs_and_adds_suggested_bologna_outcomes()
    {
        var cat = BolognaCatalog.All[0]; // dersin Bologna listesi var, derse henüz çıktı eklenmemiş
        int courseId;
        using (var db = NewDb())
        {
            var c = new Course { Code = cat.Code, Name = "Bologna dersi", AcademicYear = "2026-2027", DepartmentId = users["i1"].DepartmentId!.Value, InstructorId = users["i1"].Id };
            db.Courses.Add(c);
            await db.SaveChangesAsync();
            courseId = c.Id;
        }
        Assert.Equal(cat.Outcomes.Count, (await As("i1").Courses.GetAsync(courseId)).CatalogOutcomes.Count);
        var exam = await As("i1").Courses.CreateExamAsync(courseId, new CreateExamRequest(ExamType.Midterm, ExamFormat.OpenEnded));
        await As("i1").Exams.SaveQuestionsAsync(exam.Id, new SaveQuestionsRequest(100, new List<decimal> { 50, 50 }));
        await As("i1").Exams.SaveDocumentAsync(exam.Id, new UploadedFile("sorular.pdf", Text("%PDF")));
        ai.Runs = [[new(1, 1, 0, "g", "s1"), new(2, 2, 0, "g", "s2")], [new(1, 1, 0, "g", "s1"), new(2, 3, 0, "g", "s2")]];

        var r = await As("i1").Exams.SuggestOutcomesAsync(exam.Id, "A");
        var desc = r.Outcomes.ToDictionary(o => o.Id, o => o.Description);
        Assert.Equal(new[] { (1, cat.Outcomes[0]) }, r.Links.Select(l => (l.QuestionNo, desc[l.LearningOutcomeId])));
        Assert.Equal(new[] { cat.Outcomes[1], cat.Outcomes[2] }, r.Uncertain.Select(l => desc[l.LearningOutcomeId]));
        Assert.Equal(3, r.Outcomes.Count); // yalnız önerilen Bologna çıktıları derse eklendi
        Assert.Contains(r.Warnings, w => w.Contains("2 öneride iki değerlendirme farklı"));
        Assert.Equal(cat.Outcomes.Count - 3, (await As("i1").Courses.GetAsync(courseId)).CatalogOutcomes.Count);
        // Aynı Bologna çıktısını ikinci kez eklemek yeni satır açmaz (boşluk/büyük harf farkı yok sayılır).
        var again = await As("i1").Courses.AddOutcomeAsync(courseId, new CreateOutcomeRequest("  " + cat.Outcomes[0].ToUpper(new System.Globalization.CultureInfo("tr-TR")) + " "));
        Assert.Equal(r.Links[0].LearningOutcomeId, again.Id);
    }

    [Fact]
    public void Gemini_response_yields_model_version_and_suggestions()
    {
        const string res = """
            {"candidates":[{"content":{"parts":[{"text":"{\"suggestions\":[{\"questionNo\":1,\"primary\":2,\"secondary\":0,\"reason\":\"Döngü\"}]}"}]}}],
             "modelVersion":"gemini-x-flash-001","usageMetadata":{"promptTokenCount":1200,"candidatesTokenCount":80,"thoughtsTokenCount":300,"totalTokenCount":1580}}
            """;
        var (model, r) = GeminiExamAi.Parse<GeminiExamAi.OutcomeResult>(res, "gemini-flash-latest");
        Assert.Equal("gemini-x-flash-001", model);
        Assert.Equal((new AiUsage(1200, 80, 300), 1580), (AiUsage.From(res), AiUsage.From(res).Total));
        Assert.Equal(new AiUsage(0, 0, 0), AiUsage.From("""{"candidates":[]}""")); // sayaç yoksa sıfır
        Assert.Equal(new AiOutcomeSuggestion(1, 2, 0, "Döngü"), Assert.Single(r!.Suggestions));
        // Güvenlik filtresi yanıtı keserse içerik gelmez: anlaşılır hata.
        Assert.Equal(502, Assert.Throws<AppException>(() => GeminiExamAi.Parse<GeminiExamAi.KeyResult>("""{"candidates":[{"finishReason":"SAFETY"}]}""", "m")).Status);
    }

    [Fact]
    public async Task History_lists_same_course_code_across_years_within_scope_with_term_results()
    {
        // i1 bu dersi geçen yıl da vermiş; i2 aynı kodu kendi bölümünde açmış (i1 görmez, dekan görür).
        using (var db = NewDb())
        {
            db.Courses.Add(new Course { Code = "330i1", Name = "Ders i1", AcademicYear = "2025-2026", DepartmentId = users["i1"].DepartmentId!.Value, InstructorId = users["i1"].Id });
            db.Courses.Add(new Course { Code = "330i1", Name = "Ders i1", AcademicYear = "2025-2026", DepartmentId = users["i2"].DepartmentId!.Value, InstructorId = users["i2"].Id });
            db.SaveChanges();
        }

        // Bu yıl tamamlanmış açık uçlu final: 100 ve 20 puan, vize yok -> ortalamalar 60 (CC, geçti) ve 12 (FF).
        var i1 = As("i1");
        var exam = await i1.Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Final, ExamFormat.OpenEnded));
        await i1.Exams.UploadAsync(exam.Id, Array.Empty<UploadedOptic>(), new[] { new UploadedFile("l.xlsx", ClassList(("233301001", "A"), ("233301002", "B"))) });
        await i1.Exams.SaveQuestionsAsync(exam.Id, new SaveQuestionsRequest(100, new List<decimal> { 100 }));
        var students = await i1.Exams.StudentsAsync(exam.Id);
        await i1.Exams.QuestionScoresAsync(exam.Id, students.Select(s => new QuestionScoresUpdate(s.Id,
            new Dictionary<int, decimal> { [1] = s.StudentNo == "233301001" ? 100 : 20 })).ToList());
        await i1.Exams.SaveQuestionOutcomesAsync(exam.Id, new SaveQuestionOutcomesRequest(new List<QuestionOutcomeDto>()));

        var mine = await As("i1").Courses.HistoryAsync(courses["i1"].Id);
        Assert.Equal(new[] { "2025-2026", "2026-2027" }, mine.Select(r => r.AcademicYear));
        Assert.Null(mine[0].TermPassRate);
        Assert.Equal((2, 36m, 50m), (mine[1].TermStudentCount, mine[1].TermAverage, mine[1].TermPassRate));
        Assert.Equal(60m, Assert.Single(mine[1].Exams).Mean);
        Assert.Equal(3, (await As("dean1").Courses.HistoryAsync(courses["i1"].Id)).Count);
    }

    [Fact]
    public async Task Optic_format_change_applies_only_after_dean_approval()
    {
        AdminService Admin(string who) => As(who).Admin;
        var before = (await Admin("admin").OpticTemplatesAsync()).First();
        await Admin("admin").RequestOpticChangeAsync(before.Id, before.Settings with { NameEnd = 19, ExamTypeStart = 20, ExamTypeEnd = 20, StudentNoStart = 21, StudentNoEnd = 29, BookletStart = 30, BookletEnd = 30, AnswersStart = 31 });
        await Admin("admin").RequestOpticChangeAsync(null, before.Settings with { Name = "Yeni Okuyucu" });
        var dup = await Assert.ThrowsAsync<AppException>(() => Admin("admin").RequestOpticChangeAsync(null, before.Settings));
        Assert.Equal(StatusCodes.Status409Conflict, dup.Status); // şablon adları tekil

        Assert.Equal(before.Settings, (await Admin("admin").OpticTemplatesAsync()).First().Settings); // onaysız uygulanmaz
        Assert.Equal(2, (await Admin("admin").OpticTemplatesAsync()).Count);
        var pending = await Admin("dean1").PendingOpticChangesAsync();
        var change = Assert.Single(pending, p => p.TemplateId == before.Id);
        Assert.Equal(19, change.Proposed.NameEnd);
        Assert.Null(Assert.Single(pending, p => p.TemplateId is null).Current);
        var ex = await Assert.ThrowsAsync<AppException>(() => Admin("admin").ResolveOpticChangeAsync(change.Id, approve: true));
        Assert.Equal(StatusCodes.Status403Forbidden, ex.Status);

        foreach (var p in pending) await Admin("dean1").ResolveOpticChangeAsync(p.Id, approve: true);
        var after = await Admin("admin").OpticTemplatesAsync();
        Assert.Equal(31, after.First(t => t.Id == before.Id).Settings.AnswersStart);
        Assert.Contains(after, t => t.Settings.Name == "Yeni Okuyucu");
        Assert.Empty(await Admin("dean1").PendingOpticChangesAsync());

        // Dekan ortak şablonu değiştiremez; kendi fakültesine şablon ekler ve onu düzenler, onay beklemeden uygulanır.
        Assert.Equal(403, await StatusOf(() => Admin("dean1").RequestOpticChangeAsync(before.Id, before.Settings with { AnswersStart = 40 })));
        Assert.True((await Admin("dean1").RequestOpticChangeAsync(null, before.Settings with { Name = "F1 okuyucu", AnswersStart = 40, Reason = "fakülte okuyucusu" })).Applied);
        var own = Assert.Single(await Admin("dean1").OpticTemplatesAsync(), t => t.FacultyId != null);
        Assert.Equal((users["dean1"].FacultyId, "F1", true, 40), (own.FacultyId, own.FacultyName, own.CanEdit, own.Settings.AnswersStart));
        Assert.True((await Admin("dean1").RequestOpticChangeAsync(own.Id, own.Settings with { AnswersStart = 41, Reason = "sütun kaydı düzeltildi" })).Applied);
        Assert.False((await Admin("dean1").OpticTemplatesAsync()).First(t => t.Id == before.Id).CanEdit);
        Assert.Empty(await Admin("dean1").PendingOpticChangesAsync());
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => Admin("i1").RequestOpticChangeAsync(before.Id, before.Settings))).Status);
    }

    [Fact]
    public async Task Extra_field_kinds_fix_the_width_name_and_whether_it_is_masked()
    {
        AdminService Dean() => As("dean1").Admin;
        var common = (await Dean().OpticTemplatesAsync()).First().Settings;
        // Kimlik no 11 sütun olmalı; salon en çok 6; bilinmeyen tür reddedilir.
        Assert.Equal(400, await StatusOf(() => Dean().RequestOpticChangeAsync(null, common with { Name = "K1", ExtraKind = "kimlik", ExtraStart = 130, ExtraEnd = 135 })));
        Assert.Equal(400, await StatusOf(() => Dean().RequestOpticChangeAsync(null, common with { Name = "K2", ExtraKind = "salon", ExtraStart = 130, ExtraEnd = 140 })));
        Assert.Equal(400, await StatusOf(() => Dean().RequestOpticChangeAsync(null, common with { Name = "K3", ExtraKind = "uydurma", ExtraStart = 130, ExtraEnd = 131 })));
        await Dean().RequestOpticChangeAsync(null, common with { Name = "K4", ExtraKind = "kimlik", ExtraStart = 130, ExtraEnd = 140, Reason = "kimlik alanı" });
        var t = (await Dean().OpticTemplatesAsync()).Single(x => x.Settings.Name == "K4").Settings;
        Assert.Equal(("kimlik", "Kimlik No"), (t.ExtraKind, t.ExtraLabel)); // ad verilmezse türün adı
        Assert.Equal(["kimlik", "salon", "sira", "grup", "derskodu"], OpticExtraKinds.All.Select(k => k.Key));

        // Biçim denetimi ve maskeleme: kimlik maskelenir, salon kalır.
        Assert.True(OpticExtraKinds.Valid(OpticExtraKinds.Find("kimlik")!, "12345678901"));
        Assert.False(OpticExtraKinds.Valid(OpticExtraKinds.Find("kimlik")!, "1234567890A"));
        Assert.True(OpticExtraKinds.Valid(OpticExtraKinds.Find("salon")!, "A101"));
        Assert.False(OpticExtraKinds.Valid(OpticExtraKinds.Find("salon")!, "ÇOK UZUN SALON"));
        var student = new StudentReportDto("233301001", "Ali Veli", "A", 50, [], [], 1, false, true, "A101");
        var r = new ExamReportDto(1, 1, "X", "Y", ExamType.Midterm, ExamFormat.MultipleChoice, ["A"], 100, 1, 1, 0, null!, [], [], [], [student], [], 50, 70, null, null, null, "Salon", ExtraIsIdentity: false);
        Assert.Equal("A101", ReportBuilder.Anonymize(r).Students[0].Extra);
        Assert.Equal("•••", ReportBuilder.Anonymize(r with { ExtraIsIdentity = true }).Students[0].Extra);
    }

    [Fact]
    public async Task Dean_sets_the_faculty_active_template_directly_with_a_reason_and_the_extra_field_keeps_its_name()
    {
        AdminService Dean() => As("dean1").Admin;
        var common = (await Dean().OpticTemplatesAsync()).First();
        // Gerekçesiz dekan kaydı reddedilir; gerekçeyle hemen uygulanır (onay gerekmez).
        Assert.Equal(400, await StatusOf(() => Dean().RequestOpticChangeAsync(null, common.Settings with { Name = "F1 A", ExtraLabel = "Salon" })));
        Assert.True((await Dean().RequestOpticChangeAsync(null, common.Settings with { Name = "F1 A", ExtraLabel = "Salon", IsActive = true, Reason = "yeni okuyucu" })).Applied);
        Assert.True((await Dean().RequestOpticChangeAsync(null, common.Settings with { Name = "F1 B", IsActive = true, Reason = "ikinci okuyucu" })).Applied);
        var list = await Dean().OpticTemplatesAsync();
        Assert.Equal(["F1 B"], list.Where(t => t.Settings.IsActive).Select(t => t.Settings.Name)); // aktif: son seçilen
        Assert.Equal("Salon", list.Single(t => t.Settings.Name == "F1 A").Settings.ExtraLabel);

        // Ortak şablonu da aktif seçebilir (şablonu değiştirmeden); gerekçe zorunlu; yalnız dekan; başka fakülteyi etkilemez.
        Assert.Equal(400, await StatusOf(() => Dean().SetActiveTemplateAsync(common.Id, " ")));
        Assert.Equal(403, await StatusOf(() => As("admin").Admin.SetActiveTemplateAsync(common.Id, "admin seçemez")));
        await Dean().SetActiveTemplateAsync(common.Id, "ortak okuyucuya dönüldü");
        Assert.Equal([common.Id], (await Dean().OpticTemplatesAsync()).Where(t => t.Settings.IsActive).Select(t => t.Id));
        Assert.False((await As("admin").Admin.OpticTemplatesAsync()).First(t => t.Id == common.Id).Settings.IsActive); // ortak şablonun kendi işareti değişmedi
        Assert.Contains(await As("admin").Audit.ListAsync(null), a => a.Action == "Aktif optik formu değişti" && a.Reason == "ortak okuyucuya dönüldü" && a.NewValue == common.Settings.Name);
        await Dean().SetActiveTemplateAsync(null, "otomatiğe dönüldü"); // seçim kalkar
        Assert.Empty((await Dean().OpticTemplatesAsync()).Where(t => t.Settings.IsActive));
    }

    [Fact]
    public async Task Dean_can_change_letter_grades_but_head_and_instructor_cannot()
    {
        var g = await As("admin").Admin.GradingAsync();
        var scale = g.Scale.Select(b => b.Letter == g.Scale.MaxBy(x => x.Min)!.Letter ? b with { Min = b.Min - 1 } : b).ToList();
        var saved = await As("dean1").Admin.SaveGradingAsync(g with { Scale = scale });
        Assert.Equal(g.Scale.Max(b => b.Min) - 1, saved.Scale.Max(b => b.Min));
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => As("head1").Admin.SaveGradingAsync(g))).Status);
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => As("i1").Admin.SaveGradingAsync(g))).Status);
    }

    [Fact]
    public async Task Optic_preview_reads_sample_with_unsaved_settings_like_the_upload()
    {
        var selcuk = (await As("dean1").Admin.OpticTemplatesAsync()).Single(t => t.Settings.Name == Seeder.SelcukOpticName).Settings;
        var file = Convert.ToBase64String(File.ReadAllBytes(Samples("optik/gercek/ornek_optik_cikti.txt")));
        var preview = await As("admin").Admin.OpticPreviewAsync(new OpticPreviewRequest(selcuk, file));
        Assert.Equal(15, preview.RecordCount);
        Assert.Equal(new[] { 1, 2 }, preview.KeyLines);
        Assert.Equal(new[] { "A", "B" }, preview.Keys.Keys.Order());
        var first = preview.Records[0];
        Assert.Equal(("193301103", "MEHMET AK", "A", "1"), (first.StudentNo, first.FullName, first.Booklet, first.ExamType));

        // Kaydedilmemiş yanlış ayar: ad sütunu kayınca ad bozuk okunur (önizleme bunu kayıttan önce gösterir).
        var shifted = await As("admin").Admin.OpticPreviewAsync(new OpticPreviewRequest(selcuk with { NameStart = 23 }, file));
        Assert.Equal("HMET AK", shifted.Records[0].FullName); // 21-22 ("ME") atlandı
        await Assert.ThrowsAsync<AppException>(() => As("admin").Admin.OpticPreviewAsync(new OpticPreviewRequest(selcuk with { NameEnd = 45 }, file))); // cevaplarla çakışır
        // Cevaplara bitiş verilince cevaplar başa alınabilir; bitişsiz (satır sonuna kadar) cevaplar başka alanın önünde olamaz.
        var moved = selcuk with { AnswersStart = 0, AnswersEnd = 19, StudentNoStart = 21, StudentNoEnd = 29, ExamTypeStart = 30, ExamTypeEnd = 30, BookletStart = 31, BookletEnd = 31, NameStart = 32, NameEnd = 52 };
        await As("admin").Admin.OpticPreviewAsync(new OpticPreviewRequest(moved, file));
        await Assert.ThrowsAsync<AppException>(() => As("admin").Admin.OpticPreviewAsync(new OpticPreviewRequest(moved with { AnswersEnd = -1 }, file)));
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => As("i1").Admin.OpticPreviewAsync(new OpticPreviewRequest(selcuk, file)))).Status);
    }

    // ---------- Bologna'dan dersleri getir + ikinci öğretim elemanı ----------

    [Fact]
    public void Bologna_parsers_read_the_real_pages()
    {
        var programs = BolognaClient.ParsePrograms(File.ReadAllText(Samples("bologna/programlar.html")));
        var cs = Assert.Single(programs, p => p.Id == "teknoloji-bilgisayar_muhendisligi-bilgisayar_muhendisligi-lisans");
        Assert.Equal(("Bilgisayar Mühendisliği", "Teknoloji Fakültesi", "Lisans"), (cs.Name, cs.Faculty, cs.Level));

        var list = BolognaClient.ParseCourses(File.ReadAllText(Samples("bologna/dersler.html")));
        Assert.Equal(23, list.Count);
        Assert.Equal(new BolognaCourse("3301151", "MATEMATİK-1", 1, 6, false, "38467"), list[0]);
        Assert.Equal(new[] { 1, 2, 3 }, list.Select(c => c.Semester).Distinct());

        var detail = BolognaClient.ParseDetail(File.ReadAllText(Samples("bologna/ders-ayrinti.html")));
        Assert.Equal((4, 0, 6, 6), (detail.TheoryHours, detail.PracticeHours, detail.Ects, detail.Outcomes.Count));
        // ÖÇ×PÇ tablosu: 11 program çıktısı, işaretli kutular D.Ö.Ç. sırasına göre.
        Assert.Equal(11, detail.ProgramOutcomes!.Count);
        Assert.StartsWith("Matematik, temel bilimler", detail.ProgramOutcomes[1]);
        Assert.Equal(17, detail.ProgramLinks!.Values.Sum(l => l.Count));
        Assert.Contains(1, detail.ProgramLinks[1]);
        Assert.StartsWith("Temel sayı kümelerini", detail.Outcomes[0]);
        Assert.Equal("Türev uygulamaları ile grafik çizimi yapabilme", detail.Outcomes[5]);
        // İSG-2 gibi derslerde Bologna "-" yazar: boş yer tutucu çıktı sayılmaz.
        Assert.Empty(BolognaClient.ParseDetail("<table><tr><td>D.Ö.Ç.1</td><td> - </td><td>İyi</td></tr></table>").Outcomes);
    }

    sealed class FakeBologna : IBolognaClient
    {
        public List<BolognaCourse> Courses = new();
        public Dictionary<string, BolognaCourseDetail> Details = new();
        public List<BolognaProgram> Programs = [new("p1", "Program 1", "F1", "Lisans")];
        public Task<List<BolognaProgram>> ProgramsAsync() => Task.FromResult(Programs);
        public Task<List<BolognaCourse>> CoursesAsync(string programId) => Task.FromResult(Courses);
        public Task<BolognaCourseDetail> DetailAsync(string programId, string detailId) => Task.FromResult(Details[detailId]);
        public List<StaffMember> Staff = [];
        public Task<List<StaffMember>> StaffAsync(string programId) => Task.FromResult(Staff);
        /// <summary>Üniversite personel araması: ad içeren kişiler (adaş/benzer ad da döner, servis tam adı seçer).</summary>
        public List<StaffMember> Directory = [];
        public List<string> Searched = [];
        public Task<List<StaffMember>> FindStaffAsync(string name)
        {
            Searched.Add(name);
            return Task.FromResult(Directory.Where(m => m.Name.Contains(name.Split(' ')[^1])).ToList());
        }
    }

    [Fact]
    public async Task Instructor_searches_own_department_bologna_catalog_with_active_term_for_course_request()
    {
        var fake = new FakeBologna { Programs = [new("p1", "D1", "F1", "Lisans")], Courses = [new("3301151", "MATEMATİK-1", 1, 6, false, "d1"), new("3301251", "FİZİK-2", 2, 5, false, "d2")] };
        var x = As("i1");
        var svc = new BolognaService(x.Db, x.Access, x.Audit, fake);
        var all = await svc.CatalogAsync(null);
        Assert.True(all.Available);
        Assert.Equal((CourseService.CurrentAcademicYear(), CourseService.CurrentSeason()), (all.AcademicYear, all.Season));
        Assert.Equal(["3301151"], (await svc.CatalogAsync("matematik")).Courses.Select(c => c.Code)); // ada göre, büyük/küçük harf duyarsız
        Assert.Equal(["3301251"], (await svc.CatalogAsync("1251")).Courses.Select(c => c.Code)); // koda göre
        var head = As("head1");
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => new BolognaService(head.Db, head.Access, head.Audit, fake).CatalogAsync(null))).Status);
    }

    BolognaService Bologna(string who, FakeBologna fake)
    {
        var x = As(who);
        return new BolognaService(x.Db, x.Access, x.Audit, fake);
    }

    [Fact]
    public async Task Bologna_fetch_is_department_head_only_validates_year_and_keeps_course_when_detail_page_is_empty()
    {
        var fake = new FakeBologna
        {
            Programs = [new("y", "D1", "F1", "Lisans")],
            Courses = [new("3301", "DERS", 1, 5, false, "d1")],
            Details = { ["d1"] = new(0, 0, 0, []) }, // sayfa düzeni değişmiş gibi boş ayrıntı
        };
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => Bologna("admin", fake).PreviewAsync("2026-2027"))).Status);
        await Assert.ThrowsAsync<AppException>(() => Bologna("head1", fake).PreviewAsync("2026-2030"));
        var dept = users["head1"].DepartmentId!.Value;
        using (var db = NewDb())
        {
            var c = new Course { Code = "3301", Name = "DERS", AcademicYear = "2026-2027", DepartmentId = dept };
            c.Outcomes.Add(new LearningOutcome { OrderNo = 1, Description = "Eski ÖÇ" });
            db.Courses.Add(c);
            db.SaveChanges();
        }
        var r = await Bologna("head1", fake).ImportAsync(new BolognaImportRequest("2026-2027", ["3301"], "Bologna güncellemesi"));
        Assert.Equal((0, 0), (r.Created, r.Updated));
        using var check = NewDb();
        Assert.Equal("Eski ÖÇ", check.LearningOutcomes.Single(o => o.Course.Code == "3301").Description);
    }

    [Fact]
    public async Task Bologna_fetches_are_limited_per_user_from_the_database()
    {
        var fake = new FakeBologna { Programs = [new("y", "D1", "F1", "Lisans")], Courses = [new("3301", "DERS", 1, 5, false, "d1")], Details = { ["d1"] = new(3, 0, 5, ["ÖÇ1"]) } };
        for (var i = 0; i < 10; i++) await Bologna("head1", fake).PreviewAsync("2026-2027");
        Assert.Equal(429, (await Assert.ThrowsAsync<AppException>(() => Bologna("head1", fake).PreviewAsync("2026-2027"))).Status);
    }

    [Fact]
    public async Task Bologna_program_is_found_by_faculty_and_department_name_preferring_lisans()
    {
        var fake = new FakeBologna
        {
            Programs = [new("x", "d1", "F1", "Önlisans"), new("y", "D1", "f1", "Lisans"), new("z", "D1", "F2", "Lisans"), new("w", "D2", "F1", "Lisans")],
            Courses = [new("3301", "DERS", 1, 5, false, "d1")],
            Details = { ["d1"] = new(3, 0, 5, ["ÖÇ1"]) },
        };
        Assert.Null(await Bologna("head1", fake).ProgramAsync());
        var preview = await Bologna("head1", fake).PreviewAsync("2026-2027");
        Assert.Equal("y", preview.ProgramId);
        Assert.Equal("D1 (Lisans)", (await Bologna("head1", fake).ProgramAsync())!.Name);
    }

    [Fact]
    public async Task Bologna_import_into_closed_term_only_writes_program_outcome_links()
    {
        var d1 = users["head1"].DepartmentId!.Value;
        int id;
        using (var db = NewDb())
        {
            var c = new Course { Code = "3309", Name = "ESKİ AD", AcademicYear = "2026-2027", Semester = 1, DepartmentId = d1, InstructorId = users["i1"].Id };
            c.Outcomes.Add(new LearningOutcome { OrderNo = 1, Description = "ÖÇ1" });
            db.Courses.Add(c);
            db.SaveChanges();
            id = c.Id;
        }
        await As("admin").Terms.SetStatusAsync(new SetTermStatusRequest("2026-2027", TermSeason.Fall, TermStatus.Archived));
        var fake = new FakeBologna
        {
            Courses = [new("3309", "YENİ AD", 1, 5, false, "d1")],
            Details = { ["d1"] = new(3, 0, 5, ["ÖÇ1"], new() { [1] = "PÇ bir" }, new() { [1] = [1, 3] }) },
        };
        await Bologna("admin", fake).SetDepartmentProgramAsync(d1, new("p1"));
        var result = await Bologna("head1", fake).ImportAsync(new BolognaImportRequest("2026-2027", ["3309"], "Bologna güncellemesi"));
        Assert.Equal((0, 0), (result.Created, result.Updated));
        using var check = NewDb();
        Assert.Equal("1,3", check.LearningOutcomes.Single(o => o.CourseId == id).ProgramLinks);
        Assert.Equal("ESKİ AD", check.Courses.Single(c => c.Id == id).Name);
    }

    [Fact]
    public async Task Bologna_import_needs_no_approval_but_requires_a_reason_that_is_audited()
    {
        var fake = new FakeBologna { Programs = [new("y", "D1", "F1", "Lisans")], Courses = [new("3301", "DERS", 1, 5, false, "d1")], Details = { ["d1"] = new(3, 0, 5, ["ÖÇ1"]) } };
        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() => Bologna("head1", fake).ImportAsync(new BolognaImportRequest("2026-2027", ["3301"], "  ")))).Status);
        Assert.Equal(1, (await Bologna("head1", fake).ImportAsync(new BolognaImportRequest("2026-2027", ["3301"], "Ders listesi değişti"))).Created);
        Assert.Contains(As("head1").Db.AuditLogs, a => a.Action == "Bologna'dan ders aktarımı" && a.Reason == "Ders listesi değişti");
    }

    [Fact]
    public async Task Bologna_import_creates_staff_accounts_assigns_teachers_by_name_and_retires_fake_instructor_emails()
    {
        var d1 = users["head1"].DepartmentId!.Value;
        int fakeId, examined;
        using (var db = NewDb())
        {
            // Eski demo hocası ve onun sınavı girilmiş dersi: hesap ve sınav silinmez, ders gerçek hocaya geçer.
            var fake = new User { Email = "ogretim@selcuk.edu.tr", FullName = "Demo Hoca", Role = UserRole.Instructor, FacultyId = users["i1"].FacultyId, DepartmentId = d1 };
            fake.PasswordHash = AuthService.Hash(fake, Password);
            db.Users.Add(fake);
            var c = new Course { Code = "3302", Name = "ESKİ", AcademicYear = "2026-2027", DepartmentId = d1, Instructor = fake };
            c.Exams.Add(new Exam { Type = ExamType.Midterm, Format = ExamFormat.MultipleChoice });
            db.Courses.Add(c);
            db.SaveChanges();
            (fakeId, examined) = (fake.Id, c.Id);
        }
        var bologna = new FakeBologna
        {
            Programs = [new("y", "D1", "F1", "Lisans")],
            Courses =
            [
                new("3301", "YENİ", 1, 5, false, "d1"), new("3302", "ESKİ", 1, 5, false, "d2"), new("3303", "SERVİS", 1, 5, false, "d3"),
                new("3304", "FİZİK", 1, 5, false, "d4"), new("3305", "SEÇMELİ", 1, 5, false, "d5"), new("3306", "TARİH", 1, 5, false, "d6"),
            ],
            Details =
            {
                ["d1"] = new(3, 0, 5, ["ÖÇ1"], Teachers: ["DR. ÖĞRETİM ÜYESİ SEMA  SERVİ", "PROF. DR. ALİ VELİ"]),
                ["d2"] = new(3, 0, 5, ["ÖÇ1"], Teachers: ["PROF. DR. ALİ VELİ"]),
                ["d3"] = new(3, 0, 5, ["ÖÇ1"], Teachers: ["DOÇ. DR. BAŞKA BÖLÜM"]),
                ["d4"] = new(3, 0, 5, ["ÖÇ1"], Teachers: ["DOÇ.DR. ESMA FİZİKÇİ"]),
                ["d5"] = new(3, 0, 5, ["ÖÇ1"], Teachers: ["ARŞ.GÖR.DR.MUSA ASİSTAN"]),
                ["d6"] = new(3, 0, 5, ["ÖÇ1"], Teachers: ["ÖĞR.GÖR.DR. YOK KİŞİ"]),
            },
            Staff =
            [
                new("Dr. Öğr. Üyesi", "SEMA SERVİ", "semaservi@selcuk.edu.tr"), new("Prof. Dr.", "ALİ VELİ", "aliveli@selcuk.edu.tr"),
                new("Arş. Gör. Dr.", "MUSA ASİSTAN", "musa@selcuk.edu.tr"),
            ],
            // Başka birimden derse girenler: birimi sistemde bölüm olan (D3) oraya, olmayan (Fen Fakültesi) dersi alan bölüme bağlanır.
            Directory =
            [
                new("Doç. Dr.", "BAŞKA BÖLÜM", "baska@selcuk.edu.tr", "D3"),
                new("Doç. Dr.", "ESMA FİZİKÇİ", "esma@selcuk.edu.tr", "Fen Fakültesi"),
                new("Prof. Dr.", "AYŞE KİŞİOĞLU", "ayse@selcuk.edu.tr", "Tıp Fakültesi"), // "KİŞİ" araması benzer ad döndürür, atanmaz
            ],
        };
        var preview = await Bologna("head1", bologna).PreviewAsync("2026-2027");
        Assert.Equal("Dr. Öğr. Üyesi Sema Servi · Prof. Dr. Ali Veli", preview.Rows.Single(r => r.Code == "3301").Teachers);

        var r = await Bologna("head1", bologna).ImportAsync(new BolognaImportRequest("2026-2027", ["3301", "3302", "3303"], "Yıl başı"));
        Assert.Equal(2, r.Created);
        Assert.Contains(r.Notes, n => n.Contains("4 öğretim elemanı hesabı açıldı") && n.Contains("(D3)"));
        Assert.DoesNotContain(r.Notes, n => n.Contains("3303") && n.Contains("atanmadı"));
        using var check = NewDb();
        var sema = check.Users.Single(u => u.Email == "semaservi@selcuk.edu.tr");
        var ali = check.Users.Single(u => u.Email == "aliveli@selcuk.edu.tr");
        Assert.Equal(("Dr. Öğr. Üyesi Sema Servi", UserRole.Instructor, d1), (sema.FullName, sema.Role, sema.DepartmentId));
        var created = check.Courses.Single(c => c.Code == "3301" && c.AcademicYear == "2026-2027");
        Assert.Equal((sema.Id, ali.Id, true), (created.InstructorId, created.CoInstructorId, created.Active));
        var baska = check.Users.Single(u => u.Email == "baska@selcuk.edu.tr");
        Assert.Equal((check.Departments.Single(d => d.Name == "D3").Id, "Doç. Dr. Başka Bölüm"), (baska.DepartmentId!.Value, baska.FullName));
        Assert.Equal(baska.Id, check.Courses.Single(c => c.Code == "3303").InstructorId);
        var moved = check.Courses.Include(c => c.Exams).Single(c => c.Id == examined);
        Assert.Equal((ali.Id, 1), (moved.InstructorId, moved.Exams.Count));
        var retired = check.Users.Single(u => u.Id == fakeId);
        Assert.Equal(($"kaldirildi-{fakeId}@demo.invalid", false), (retired.Email, retired.IsActive));
        Assert.Contains(check.AuditLogs, a => a.Action == "Sahte hoca e-postası kaldırıldı" && a.OldValue == "ogretim@selcuk.edu.tr");
        Assert.Contains(check.AuditLogs, a => a.Action == "Öğretim elemanı Bologna'dan atandı" && a.CourseId == examined);

        // Bölüm başkanının açtığı dersler: başka fakülteden hoca da, Bologna'nın yazdığı araştırma görevlisi de atanır; bulunamayan hoca için nedeni yazan not.
        var more = await Bologna("head1", bologna).ImportAsync(new BolognaImportRequest("2026-2027", ["3304", "3305", "3306"], "Ortak dersler"));
        Assert.Equal(3, more.Created);
        Assert.Contains(more.Notes, n => n.Contains("Esma Fizikçi") && n.Contains("(Fen Fakültesi)"));
        Assert.DoesNotContain(more.Notes, n => n.Contains("3305") && n.Contains("atanmadı"));
        Assert.Contains(more.Notes, n => n.Contains("3306") && n.Contains("personel listesinde bulunamadı"));
        Assert.Contains("YOK KİŞİ", bologna.Searched);
        Assert.DoesNotContain("MUSA ASİSTAN", bologna.Searched); // bölüm listesinde olan aranmaz
        using var after = NewDb();
        var esma = after.Users.Single(u => u.Email == "esma@selcuk.edu.tr");
        Assert.Equal(d1, esma.DepartmentId);
        Assert.Equal(esma.Id, after.Courses.Single(c => c.Code == "3304").InstructorId);
        Assert.Equal(after.Users.Single(u => u.Email == "musa@selcuk.edu.tr").Id, after.Courses.Single(c => c.Code == "3305").InstructorId); // Bologna Arş. Gör.'ü yazıyor
        Assert.Null(after.Courses.Single(c => c.Code == "3306").InstructorId);
        Assert.False(after.Users.Any(u => u.Email == "ayse@selcuk.edu.tr"));
    }

    [Fact]
    public void University_staff_search_result_is_parsed_with_title_email_and_actual_unit()
    {
        var json = """
            [{"results":[
              {"title":"HASAN ULUS","excerpt":"Huğlu Meslek Yüksekokulu","url":"/icerik/personelbilgi/hasanulus","type":3,
               "metadata":{"Birim":"Huğlu Meslek Yüksekokulu","KadroBirim":"Huğlu Meslek Yüksekokulu","FiiliBirim":"Metalurji ve Malzeme Mühendisliği","Unvan":"DOÇ. DR.","E-posta":"HasanUlus@selcuk.edu.tr","PhotoUrl":"data:x"}},
              {"title":"EMİNE TATKAN","type":3,"metadata":{"Birim":"Yabancı Diller Yüksekokulu","FiiliBirim":"","Unvan":"ÖĞR. GÖR.","E-posta":"eminetatkan@selcuk.edu.tr"}},
              {"title":"Duyuru","type":1,"metadata":null}
            ],"totalResults":3,"resultsType":3,"page":0,"pageSize":0}]
            """;
        Assert.Equal(
            [new StaffMember("Doç. Dr.", "HASAN ULUS", "hasanulus@selcuk.edu.tr", "Metalurji ve Malzeme Mühendisliği"),
             new StaffMember("Öğr. Gör.", "EMİNE TATKAN", "eminetatkan@selcuk.edu.tr", "Yabancı Diller Yüksekokulu")],
            BolognaClient.ParseSearch(json));
        Assert.Empty(BolognaClient.ParseSearch("[]"));
    }

    [Fact]
    public async Task Dean_imports_all_faculty_programs_creating_missing_departments_from_course_codes()
    {
        var fake = new FakeBologna
        {
            Programs = [new("pd1", "D1", "F1", "Lisans"), new("pyeni", "YENİ BÖLÜM", "F1", "Lisans"), new("on", "D1", "F1", "Önlisans"), new("x", "D3", "F2", "Lisans")],
            Courses = [new("3305001", "DERS", 1, 5, false, "d1")],
            Details = { ["d1"] = new(3, 0, 5, ["ÖÇ1"]) },
        };
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => Bologna("head1", fake).ImportFacultyAsync(new("2026-2027", "Yıl başı")))).Status);
        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() => Bologna("dean1", fake).ImportFacultyAsync(new("2026-2027", " ")))).Status);
        var r = await Bologna("dean1", fake).ImportFacultyAsync(new("2026-2027", "Yıl başı"));
        Assert.Equal(2, r.Created); // D1 ve yeni bölüm; önlisans ve başka fakülte yok
        using var db = NewDb();
        var fresh = db.Departments.Single(d => d.Name == "YENİ BÖLÜM");
        Assert.Equal(("05", "pyeni", users["dean1"].FacultyId), (fresh.Code, fresh.BolognaProgram, (int?)fresh.FacultyId));
        Assert.Equal("pd1", db.Departments.Single(d => d.Id == users["head1"].DepartmentId).BolognaProgram);
        Assert.Null(db.Departments.Single(d => d.Name == "D3").BolognaProgram);

        // Tek bölümü yeniden çekmek: yalnız o bölüm işlenir.
        fake.Details["d1"] = new(3, 0, 6, ["ÖÇ1"]);
        var one = await Bologna("dean1", fake).ImportFacultyAsync(new("2026-2027", "Yalnız yeni bölüm", DepartmentId: fresh.Id));
        Assert.Equal((0, 1), (one.Created, one.Updated));
        using var again = NewDb();
        Assert.Equal(6, again.Courses.Single(c => c.DepartmentId == fresh.Id && c.Code == "3305001").Ects);
        Assert.Equal(5, again.Courses.Single(c => c.DepartmentId == users["head1"].DepartmentId && c.Code == "3305001").Ects);
    }

    [Fact]
    public void Department_unit_is_found_also_when_its_address_has_a_suffix()
    {
        // Teknoloji Fakültesi sayfasındaki gerçek bağlantılar (2026-12-13): Metalurji'nin adresinde "-fakulte_bolum" eki var.
        const string html = """
            <a href="/birim/teknoloji-bilgisayar_muhendisligi/6465">BM</a>
            <a href="/birim/teknoloji-metalurji_ve_malzeme_muhendisligi-fakulte_bolum/6468">MMM</a>
            <a href="/birim/teknoloji-makine_muhendisligi/6469">Makine</a>
            """;
        Assert.Equal("6465", BolognaClient.DepartmentUnit(html, "teknoloji-bilgisayar_muhendisligi"));
        Assert.Equal("6468", BolognaClient.DepartmentUnit(html, "teknoloji-metalurji_ve_malzeme_muhendisligi"));
        Assert.Null(BolognaClient.DepartmentUnit(html, "teknoloji-makine")); // başka bölümün adı önek olarak eşleşmez
        Assert.Null(BolognaClient.DepartmentUnit(html, "teknoloji-mekatronik_muhendisligi"));
    }

    [Fact]
    public void Staff_page_and_course_teachers_are_parsed_from_real_pages()
    {
        var staff = BolognaClient.ParseStaff(File.ReadAllText(Samples("bologna/personel.html")));
        Assert.Equal(16, staff.Count);
        Assert.Contains(staff, m => m == new StaffMember("Dr. Öğr. Üyesi", "SEMA SERVİ", "semaservi@selcuk.edu.tr"));
        var detail = BolognaClient.ParseDetail(File.ReadAllText(Samples("bologna/ders-ayrinti.html")));
        Assert.Equal(["DR. ÖĞRETİM ÜYESİ SEMA SERVİ"], detail.Teachers!);
    }

    [Fact]
    public async Task Bologna_import_previews_creates_with_last_years_teachers_updates_and_keeps_outcomes_of_examined_courses()
    {
        var fake = new FakeBologna
        {
            Courses = [new("330i1", "Ders i1 (yeni ad)", 1, 5, false, "d1"), new("3309", "YENİ DERS", 2, 4, true, "d2")],
            Details = { ["d1"] = new(3, 0, 5, ["ÖÇ1", "ÖÇ2 güncel"]), ["d2"] = new(2, 2, 4, ["Bir", "İki", "Üç"]) },
        };
        // 3309 geçen yıl i1 tarafından verilmişti: bu yılın dersi ona açılır.
        using (var db = NewDb())
        {
            db.Courses.Add(new Course { Code = "3309", Name = "ESKİ", AcademicYear = "2025-2026", DepartmentId = users["i1"].DepartmentId!.Value, InstructorId = users["i1"].Id });
            db.SaveChanges();
        }

        // Bölüm başkanı program listesini göremez, programı admin bağlar.
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => Bologna("head1", fake).ProgramsAsync())).Status);
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => Bologna("i1", fake).ProgramsAsync())).Status);
        var d1 = users["head1"].DepartmentId!.Value;
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => Bologna("head1", fake).SetDepartmentProgramAsync(d1, new("p1")))).Status);
        // "Program 1" bölüm adı D1 ile eşleşmez: otomatik bulunamaz, admin bağlamalı.
        Assert.Equal(409, (await Assert.ThrowsAsync<AppException>(() => Bologna("head1", fake).PreviewAsync("2026-2027"))).Status);
        await Assert.ThrowsAsync<AppException>(() => Bologna("admin", fake).SetDepartmentProgramAsync(d1, new("uydurma")));
        await Bologna("admin", fake).SetDepartmentProgramAsync(d1, new("p1"));
        Assert.Equal("Program 1 (Lisans)", (await Bologna("head1", fake).ProgramAsync())!.Name);

        var preview = await Bologna("head1", fake).PreviewAsync("2026-2027");
        var existing = preview.Rows.Single(r => r.Code == "330i1");
        Assert.Equal("Güncellenecek", existing.Status);
        Assert.Contains(existing.Changes, c => c.StartsWith("Ad:"));
        Assert.Contains("Öğrenme çıktıları", existing.Changes);
        var fresh = preview.Rows.Single(r => r.Code == "3309");
        Assert.Equal(("Yeni", "i1", 2, 2, true), (fresh.Status, fresh.Teachers, fresh.TheoryHours, fresh.PracticeHours, fresh.Elective));

        var result = await Bologna("head1", fake).ImportAsync(new BolognaImportRequest("2026-2027", ["330i1", "3309"], "Bologna güncellemesi"));
        Assert.Equal((1, 1, 0), (result.Created, result.Updated, result.Unchanged));
        using (var db = NewDb())
        {
            var created = db.Courses.Include(c => c.Outcomes).Single(c => c.Code == "3309" && c.AcademicYear == "2026-2027");
            Assert.Equal((users["i1"].Id, true, 2, 4, true), (created.InstructorId, created.Active, created.Semester, created.Ects, created.Elective));
            Assert.Equal(new[] { "Bir", "İki", "Üç" }, created.Outcomes.OrderBy(o => o.OrderNo).Select(o => o.Description));
            var updated = db.Courses.Include(c => c.Outcomes).Single(c => c.Id == courses["i1"].Id);
            Assert.Equal("Ders i1 (yeni ad)", updated.Name);
            Assert.Equal(new[] { "ÖÇ1", "ÖÇ2 güncel" }, updated.Outcomes.OrderBy(o => o.OrderNo).Select(o => o.Description));
        }
        Assert.Equal("Aynı", (await Bologna("head1", fake).PreviewAsync("2026-2027")).Rows.Single(r => r.Code == "330i1").Status);

        // Sınavı girilmiş dersin öğrenme çıktıları değişmez (soru eşleşmeleri bozulmasın), diğer bilgileri güncellenir.
        await As("i1").Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Midterm, ExamFormat.MultipleChoice));
        fake.Details["d1"] = new(3, 1, 5, ["Tamamen başka"]);
        var again = await Bologna("head1", fake).ImportAsync(new BolognaImportRequest("2026-2027", ["330i1", "yok"], "Bologna güncellemesi"));
        Assert.Equal(1, again.Updated);
        Assert.Contains(again.Notes, n => n.Contains("sınav girilmiş"));
        Assert.Contains(again.Notes, n => n.Contains("yok"));
        using (var db = NewDb())
        {
            var c = db.Courses.Include(x => x.Outcomes).Single(x => x.Id == courses["i1"].Id);
            Assert.Equal(1, c.PracticeHours);
            Assert.Equal(new[] { "ÖÇ1", "ÖÇ2 güncel" }, c.Outcomes.OrderBy(o => o.OrderNo).Select(o => o.Description));
        }
    }

    [Fact]
    public async Task Second_instructor_has_equal_rights_and_can_be_removed()
    {
        using (var db = NewDb())
        {
            var u = new User { Email = "i5@x.edu.tr", FullName = "i5", Role = UserRole.Instructor, FacultyId = users["i1"].FacultyId, DepartmentId = users["i1"].DepartmentId };
            u.PasswordHash = AuthService.Hash(u, Password);
            db.Users.Add(u);
            db.SaveChanges();
            users["i5"] = u;
        }
        var id = courses["i1"].Id;
        await Assert.ThrowsAsync<AppException>(() => As("i1").Courses.AssignCoInstructorAsync(id, new AssignCoInstructorRequest(users["i5"].Id)));
        await Assert.ThrowsAsync<AppException>(() => As("head1").Courses.AssignCoInstructorAsync(id, new AssignCoInstructorRequest(users["i2"].Id))); // başka bölüm
        await Assert.ThrowsAsync<AppException>(() => As("head1").Courses.AssignCoInstructorAsync(id, new AssignCoInstructorRequest(users["i1"].Id))); // zaten sorumlu

        await As("head1").Courses.AssignCoInstructorAsync(id, new AssignCoInstructorRequest(users["i5"].Id));
        var seen = Assert.Single(await As("i5").Courses.ListAsync(null));
        Assert.True(seen.IsResponsible && seen.CanEdit);
        Assert.Equal("i5", seen.CoInstructorName);
        await As("i5").Courses.AddOutcomeAsync(id, new CreateOutcomeRequest("İkinci hocanın ÖÇ'si")); // yalnız sorumlunun yapabildiği iş
        Assert.Equal("i1 · İkinci öğretim elemanı: i5", CourseService.Teachers(await As("head1").Db.Courses.Include(c => c.Instructor).Include(c => c.CoInstructor).SingleAsync(c => c.Id == id)));

        await As("head1").Courses.AssignCoInstructorAsync(id, new AssignCoInstructorRequest(null));
        Assert.Empty(await As("i5").Courses.ListAsync(null));
    }

    /// <summary>Repodaki samples/ klasörü (test çıktı klasöründen yukarı doğru aranır).</summary>
    static string Samples(string file)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "samples"))) return Path.Combine(d.FullName, "samples", file);
        throw new DirectoryNotFoundException("samples");
    }

    /// <summary>Hocanın verdiği gerçek okuyucu çıktısı: anahtarlar 000000000 numaralı satırlarda, iki kitapçık tek dosyada.</summary>
    [Fact]
    public async Task Real_reader_output_picks_its_template_and_scores_both_booklets()
    {
        var i1 = As("i1");
        var exam = await i1.Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Midterm, ExamFormat.MultipleChoice));
        var result = await i1.Exams.UploadAsync(exam.Id,
            new[] { new UploadedOptic("ornek_optik_cikti.txt", File.OpenRead(Samples("optik/gercek/ornek_optik_cikti.txt")), "A") },
            new[] { new UploadedFile("Sinif_Listesi.xlsx", File.OpenRead(Samples("optik/gercek/Sinif_Listesi.xlsx"))) });

        Assert.DoesNotContain(result.Warnings, w => w.Contains("cevap anahtarı satırı bulunamadı"));
        Assert.Equal((15, 17, true, 25), (result.OpticRows, result.ClassListRows, result.AnswerKeyDetected, result.QuestionCount));
        Assert.Contains(result.Warnings, w => w.StartsWith("Optikteki 2133110 2") && w.Contains("öneri: 213311042"));
        Assert.Contains(result.Warnings, w => w.StartsWith("Optikteki 223301027") && w.Contains("öneri: 203301027"));

        var students = await i1.Exams.StudentsAsync(exam.Id);
        Assert.Equal("B", students.Single(s => s.StudentNo == "233311060").Booklet);
        Assert.Equal(84m, students.Single(s => s.StudentNo == "213301114").RawScore); // A kitapçığı: 1, 3, 5 ve 6. sorular yanlış, 21/25 doğru

        // Şüpheli eşleşmeler onaysız birleşmez: hoca öneriyi onaylayınca eşleşir.
        var matching = await i1.Exams.MatchingAsync(exam.Id);
        var suggested = matching.Where(m => m.Status == MatchStatus.OnlyInOptic).ToList();
        Assert.Equal(2, suggested.Count);
        foreach (var m in suggested) matching = await i1.Exams.FixMatchAsync(exam.Id, new MatchFixRequest(m.StudentId, m.SuggestedStudentId!.Value));
        Assert.DoesNotContain(matching, m => m.Status == MatchStatus.OnlyInOptic);
        Assert.Equal(new[] { "223301016", "233311045" }, matching.Where(m => m.Status == MatchStatus.OnlyInList).Select(m => m.StudentNo)); // sınava girmeyenler
    }

    [Fact]
    public async Task Edge_case_optic_sample_scores_and_warns_as_documented()
    {
        var i1 = As("i1");
        var exam = await i1.Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Midterm, ExamFormat.MultipleChoice));
        var result = await i1.Exams.UploadAsync(exam.Id,
            new[] { new UploadedOptic("hatali-durumlar.txt", File.OpenRead(Samples("optik/hatali-durumlar.txt")), "A") },
            new[] { new UploadedFile("liste.xlsx", File.OpenRead(Samples("demo-sinif-listesi.xlsx"))) });

        Assert.Contains(result.Warnings, w => w.Contains("iptal sayıldı: 6"));
        Assert.Contains(result.Warnings, w => w.StartsWith("233301001 numarası optiklerde 2 kez"));
        Assert.Contains(result.Warnings, w => w.StartsWith("1 satırda sınav türü"));
        Assert.Contains(result.Warnings, w => w.Contains("Optikteki 33301006"));

        var scores = (await i1.Exams.StudentsAsync(exam.Id)).Where(s => s.InOptic).GroupBy(s => s.StudentNo).ToDictionary(g => g.Key, g => g.First().RawScore);
        Assert.Equal(100m, scores["233301009"]); // küçük harfli cevaplar
        Assert.Equal(5m, scores["233301002"]); // yalnız iptal soru
        Assert.Equal(30m, scores["233301005"]); // kısa satır: 5 doğru + iptal soru
        Assert.False(scores.ContainsKey("233301006")); // eksik haneli numara onaysız birleşmez
        var m = Assert.Single(await i1.Exams.MatchingAsync(exam.Id), r => r.StudentNo == "33301006");
        await i1.Exams.FixMatchAsync(exam.Id, new MatchFixRequest(m.StudentId, m.SuggestedStudentId!.Value));
        Assert.Equal(100m, (await i1.Exams.StudentsAsync(exam.Id)).Single(s => s.StudentNo == "233301006").RawScore);
        Assert.Contains(await i1.Exams.MatchingAsync(exam.Id), m => m.StudentNo == "239999999" && m.Status == MatchStatus.OnlyInOptic);
    }

    static async Task<int> StatusOf(Func<Task> act) => (await Assert.ThrowsAsync<AppException>(act)).Status;

    static Stream Text(string s) => new MemoryStream(Encoding.UTF8.GetBytes(s));

    static Stream ClassList(params (string No, string Name)[] rows)
    {
        using var wb = new ClosedXML.Excel.XLWorkbook();
        var ws = wb.AddWorksheet("L");
        ws.Cell(1, 1).Value = "Öğrenci No";
        ws.Cell(1, 2).Value = "Ad Soyad";
        for (var i = 0; i < rows.Length; i++)
        {
            ws.Cell(i + 2, 1).Value = rows[i].No;
            ws.Cell(i + 2, 2).Value = rows[i].Name;
        }
        var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public async Task Reupload_reports_fuzzy_match_keeps_outcome_links_of_same_shape_and_reopens_exam()
    {
        var exam = await As("i1").Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Midterm, ExamFormat.MultipleChoice));
        // Numara baştaki hanesi eksik kodlanmış: 33301001 -> listedeki 233301001.
        Task<UploadResultDto> Upload(string? reason = null) => As("i1").Exams.UploadAsync(exam.Id,
            new[] { new UploadedOptic("a.txt", Text("CEVAP ANAHTARI          AB\nALIVELI      V33301001  AB\n"), "A") },
            new[] { new UploadedFile("l.xlsx", ClassList(("233301001", "Ali Veli"))) }, reason);

        Assert.Contains((await Upload()).Warnings, w => w.Contains("33301001") && w.Contains("öneri: 233301001"));
        var outcomes = (await As("i1").Courses.GetAsync(courses["i1"].Id)).Outcomes;
        await As("i1").Exams.SaveQuestionOutcomesAsync(exam.Id, new SaveQuestionOutcomesRequest(new List<QuestionOutcomeDto>
        {
            new("A", 1, outcomes[0].Id), new("A", 2, outcomes[1].Id),
        }));

        await Assert.ThrowsAsync<AppException>(() => Upload()); // sonuçlar kesinleşti: yeniden yükleme gerekçe ister
        await Upload("Yanlış optik dosyası yüklenmişti");
        var detail = await As("i1").Exams.GetAsync(exam.Id);
        Assert.False(detail.IsCompleted);
        Assert.Equal(2, detail.CurrentStep);
        Assert.Equal(2, detail.QuestionOutcomes.Count);
    }

    [Fact]
    public async Task Absent_student_gets_manual_answers_or_is_marked_failed()
    {
        var i1 = As("i1");
        var exam = await i1.Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Midterm, ExamFormat.MultipleChoice));
        await i1.Exams.UploadAsync(exam.Id,
            new[] { new UploadedOptic("a.txt", Text($"{"CEVAP ANAHTARI",-24}ABCD\n{"ALI",-13}V{"233301001",-9} ABCD\n"), "A") },
            new[] { new UploadedFile("l.xlsx", ClassList(("233301001", "Ali"), ("233301002", "Veli"))) });
        int Id(string no) => As("i1").Exams.StudentsAsync(exam.Id).Result.Single(s => s.StudentNo == no).Id;
        Task<List<MatchRowDto>> Manual(string no, string? answers, bool failed) =>
            As("i1").Exams.ManualEntryAsync(exam.Id, Id(no), new ManualEntryRequest("A", answers, failed));

        var rows = await Manual("233301002", "ab c", false); // A,B doğru, 3. boş, 4. yanlış: 2/4
        Assert.Contains(rows, r => r.StudentNo == "233301002" && r.Status == MatchStatus.Matched && r.Manual);
        Assert.Equal(50m, (await As("i1").Exams.StudentsAsync(exam.Id)).Single(s => s.StudentNo == "233301002").FinalScore);
        await Assert.ThrowsAsync<AppException>(() => Manual("233301001", "AAAA", false)); // optikten gelen kayda dokunulmaz
        await Assert.ThrowsAsync<AppException>(() => Manual("233301002", "ABCDE", false)); // soru sayısından uzun
        await Assert.ThrowsAsync<AppException>(() => Manual("233301002", "ABXD", false)); // geçersiz işaret

        rows = await Manual("233301002", null, true); // elle girişi kaldır, kaldı işaretle
        var s = (await As("i1").Exams.StudentsAsync(exam.Id)).Single(x => x.StudentNo == "233301002");
        Assert.Equal((false, true, 0m), (s.InOptic, s.MarkedFailed, s.FinalScore));
        Assert.Contains(rows, r => r.StudentNo == "233301002" && r.Status == MatchStatus.OnlyInList && r.MarkedFailed);
    }

    [Fact]
    public async Task Bonus_out_of_range_is_rejected_and_ambiguous_project_number_is_not_guessed()
    {
        var i1 = As("i1");
        var exam = await i1.Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Final, ExamFormat.OpenEnded));
        await i1.Exams.UploadAsync(exam.Id, Array.Empty<UploadedOptic>(),
            new[] { new UploadedFile("l.xlsx", ClassList(("220101001", "A"), ("230101001", "B"))) });
        var ids = (await i1.Exams.StudentsAsync(exam.Id)).Select(s => s.Id).ToList();

        var ex = await Assert.ThrowsAsync<AppException>(() => i1.Exams.BonusAsync(exam.Id, new BonusRequest(ids, -5)));
        Assert.Equal(StatusCodes.Status400BadRequest, ex.Status);

        using var wb = new ClosedXML.Excel.XLWorkbook();
        var ws = wb.AddWorksheet("P");
        ws.Cell(1, 1).Value = "101001"; // iki öğrencinin numarasının sonu: tahmin edilmemeli
        ws.Cell(1, 2).Value = 80;
        ws.Cell(2, 1).Value = "220101001";
        ws.Cell(2, 2).Value = 90;
        var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        var project = await i1.Exams.SaveComponentAsync(exam.Id, null, new SaveComponentRequest(ProjectKind.Project, null, 20));
        var r = await i1.Exams.ComponentScoresAsync(exam.Id, project.Id, ms);
        Assert.Equal(1, r.Updated);
        Assert.Equal(new[] { "101001" }, r.Unknown);

        // Birden çok ek not: adı boşsa türüne göre sıra numarası alır; paylar toplamı en çok 100.
        var quiz1 = await i1.Exams.SaveComponentAsync(exam.Id, null, new SaveComponentRequest(ProjectKind.Quiz, "", 10));
        var quiz2 = await i1.Exams.SaveComponentAsync(exam.Id, null, new SaveComponentRequest(ProjectKind.Quiz, null, 10));
        Assert.Equal(("Proje 1", "Quiz 1", "Quiz 2"), (project.Name, quiz1.Name, quiz2.Name));
        await Assert.ThrowsAsync<AppException>(() => i1.Exams.SaveComponentAsync(exam.Id, null, new SaveComponentRequest(ProjectKind.Homework, null, 61)));
        await Assert.ThrowsAsync<AppException>(() => i1.Exams.SaveComponentAsync(exam.Id, null, new SaveComponentRequest((ProjectKind)9, null, 5)));
        await i1.Exams.SaveComponentAsync(exam.Id, quiz2.Id, new SaveComponentRequest(ProjectKind.Homework, "Ödev A", 15));
        var d = await As("i1").Exams.GetAsync(exam.Id);
        Assert.Equal(new[] { ("Proje 1", 20), ("Quiz 1", 10), ("Ödev A", 15) }, d.Components.Select(c => (c.Name, c.Weight)));

        // Quiz optik .txt: varsayılan düzen (ad 0-12, tür 13, no 14-22, cevaplar 24+), ilk satır anahtar; 4 sorudan 3 doğru = 75.
        var quiz = $"{"CEVAP ANAHTARI",-24}ABCD\n{"ALI VELI",-13}Q{"220101001",-9} ABCA\n{"YOK",-13}Q{"999999999",-9} ABCD\n";
        r = await i1.Exams.ComponentScoresAsync(exam.Id, quiz1.Id, Text(quiz), "quiz.txt");
        Assert.Equal(1, r.Updated);
        Assert.Equal(new[] { "999999999" }, r.Unknown);
        var st = (await As("i1").Exams.StudentsAsync(exam.Id)).Single(s => s.StudentNo == "220101001");
        Assert.Equal((90m, 75m), (st.ComponentScores[project.Id], st.ComponentScores[quiz1.Id]));
        Assert.Equal(25.5m, st.FinalScore); // sınav 0 × 55% + 90×20% + 75×10% + ödev yok
        await Assert.ThrowsAsync<AppException>(() => i1.Exams.ComponentScoresAsync(exam.Id, quiz1.Id, Text("ALI\n"), "quiz.txt")); // anahtar yok
        await Assert.ThrowsAsync<AppException>(() => i1.Exams.ComponentScoresAsync(exam.Id, quiz1.Id, Text("x"), "notlar.csv"));

        await i1.Exams.DeleteComponentAsync(exam.Id, quiz1.Id);
        st = (await As("i1").Exams.StudentsAsync(exam.Id)).Single(s => s.StudentNo == "220101001");
        Assert.False(st.ComponentScores.ContainsKey(quiz1.Id));
        Assert.Equal(18m, st.FinalScore);
        await i1.Exams.DeleteAsync(exam.Id, "test gerekçesi"); // notu olan ek notlarla birlikte silinebilir
    }

    [Fact]
    public async Task Two_booklet_upload_takes_each_key_from_its_file_and_read_only_roles_can_view_report()
    {
        var i1 = As("i1");
        var exam = await i1.Courses.CreateExamAsync(courses["i1"].Id, new CreateExamRequest(ExamType.Final, ExamFormat.MultipleChoice));
        // A: 4 soru, B: 3 soru (farklı sorular); satır düzeni örnek.txt ile aynı.
        var a = "CEVAP ANAHTARI          ABCD\nALIVELI      F233301001 ABCD\nAYSEKAYA     F233301002 ABXX\n";
        var b = "CEVAP ANAHTARI          EDC\nCANOZTURK    F233301003 EDC\n";

        var result = await i1.Exams.UploadAsync(exam.Id,
            new[] { new UploadedOptic("a.txt", Text(a), "A"), new UploadedOptic("b.txt", Text(b), "B") },
            new[] { new UploadedFile("l.xlsx", ClassList(("233301001", "Ali Veli"), ("233301002", "Ayşe Kaya"), ("233301003", "Can Öztürk"), ("233301004", "Gelmeyen"))) });

        Assert.True(result.AnswerKeyDetected);
        Assert.Contains("soru sayıları farklı", Assert.Single(result.Warnings)); // bilgi amaçlı: A 4, B 3 soru
        var detail = await i1.Exams.GetAsync(exam.Id);
        Assert.Equal(new[] { ("A", "ABCD"), ("B", "EDC") }, detail.AnswerKeys.Select(k => (k.Booklet, string.Concat(k.Answers))));
        Assert.Equal(4, detail.Questions.Count(q => q.Booklet == "A"));
        Assert.Equal(3, detail.Questions.Count(q => q.Booklet == "B"));
        Assert.Equal(100m, detail.Questions.Where(q => q.Booklet == "B").Sum(q => q.Points));

        var students = await i1.Exams.StudentsAsync(exam.Id);
        Assert.Equal(100m, students.Single(s => s.StudentNo == "233301001").RawScore);
        Assert.Equal(50m, students.Single(s => s.StudentNo == "233301002").RawScore);
        Assert.Equal(100m, students.Single(s => s.StudentNo == "233301003").RawScore);
        Assert.False(students.Single(s => s.StudentNo == "233301004").InOptic);

        // Kitapçık bazlı ÖÇ eşleştirmesi ve tamamlama.
        var outcomes = (await i1.Courses.GetAsync(courses["i1"].Id)).Outcomes;
        await i1.Exams.SaveQuestionOutcomesAsync(exam.Id, new SaveQuestionOutcomesRequest(new List<QuestionOutcomeDto>
        {
            new("A", 1, outcomes[0].Id), new("A", 2, outcomes[0].Id), new("A", 3, outcomes[1].Id), new("A", 4, outcomes[1].Id),
            new("B", 1, outcomes[1].Id), new("B", 2, outcomes[0].Id), new("B", 3, outcomes[0].Id),
            new("B", 9, outcomes[0].Id), // olmayan soru: yok sayılır
        }));

        await Share(exam.Id); // bölüm başkanı analizi, gönderilince görür
        foreach (var who in new[] { "head1", "dean1", "admin" })
        {
            var report = await As(who).Exams.ReportAsync(exam.Id);
            Assert.Equal(3, report.AttendedCount);
            Assert.Equal(new[] { "A", "B" }, report.Booklets);
            Assert.Equal(new[] { 2, 3 }, report.Outcomes[0].QuestionNos["B"]);
            var ex = await Assert.ThrowsAsync<AppException>(() => As(who).Exams.UpdateScoresAsync(exam.Id, new List<StudentScoreUpdate>()));
            Assert.Equal(StatusCodes.Status403Forbidden, ex.Status);
        }
        var other = await Assert.ThrowsAsync<AppException>(() => As("i2").Exams.ReportAsync(exam.Id));
        Assert.Equal(StatusCodes.Status404NotFound, other.Status);

        // Yapay zekâ iyileştirme önerileri: anonim istatistik gider, dayanak (soru/oran/ÖÇ) sistemce yazılır, dayanaksız öneri atılır.
        ai.NextImprovements = [new("a", 1, 1, "Bu konuya ek örnek çözün."), new("", 0, 2, "ÖÇ2 için tekrar."), new("A", 9, 0, "Olmayan soru.")];
        var imp = await i1.Exams.SuggestImprovementsAsync(exam.Id);
        Assert.Equal(2, imp.Suggestions.Count);
        Assert.StartsWith("Kitapçık A Soru 1: başarı %", imp.Suggestions[0].Basis);
        Assert.Contains("· ÖÇ1: başarı %", imp.Suggestions[0].Basis);
        Assert.StartsWith("ÖÇ2: başarı %", imp.Suggestions[1].Basis);
        Assert.DoesNotContain("Ali Veli", ai.LastStatistics);
        Assert.DoesNotContain("233301001", ai.LastStatistics);
        Assert.Contains("Kitapçık B Soru 3", ai.LastStatistics);
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => As("dean1").Exams.SuggestImprovementsAsync(exam.Id))).Status);

        // Sınav değerlendirmesi: hocanın notu + anonim istatistik gider, metin döner, kaydedilmez.
        var eval_ = await i1.Exams.EvaluateExamAsync(exam.Id, "  • Soru 1 ifadesi belirsiz.  ");
        Assert.Equal(("sahte-model", "Sınav dengeli."), (eval_.Model, eval_.Text));
        Assert.Equal("• Soru 1 ifadesi belirsiz.", ai.LastNote);
        Assert.DoesNotContain("Ali Veli", ai.LastStatistics);
        Assert.Null((await i1.Exams.GetAsync(exam.Id)).ImprovementNote);
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => As("dean1").Exams.EvaluateExamAsync(exam.Id, null))).Status);

        var saved = await i1.Exams.SaveImprovementNoteAsync(exam.Id, new SaveImprovementNoteRequest("  Soru 1 yeniden yazılacak.  "));
        Assert.Equal("Soru 1 yeniden yazılacak.", saved.ImprovementNote);
        Assert.Equal("Soru 1 yeniden yazılacak.", (await As("dean1").Exams.GetAsync(exam.Id)).ImprovementNote); // okuyucular görür
        Assert.Contains(await i1.Audit.ListAsync(courses["i1"].Id), a => a.Action == "Değerlendirme notu" && a.NewValue == "Soru 1 yeniden yazılacak.");
    }

    [Fact]
    public async Task Head_and_dean_see_only_aggregate_analysis_and_instructor_sends_it_to_head_who_can_request_missing_ones()
    {
        var i1 = As("i1");
        var course = courses["i1"].Id;
        var exam = await i1.Courses.CreateExamAsync(course, new CreateExamRequest(ExamType.Midterm, ExamFormat.MultipleChoice));
        await i1.Exams.UploadAsync(exam.Id,
            new[] { new UploadedOptic("a.txt", Text($"{"CEVAP ANAHTARI",-24}AB\n{"ALI",-13}V{"233301001",-9} AB\n"), "A") },
            new[] { new UploadedFile("l.xlsx", ClassList(("233301001", "Ali Veli"))) });
        await i1.Exams.SaveQuestionOutcomesAsync(exam.Id, new SaveQuestionOutcomesRequest(new List<QuestionOutcomeDto>()));
        Assert.Single(await As("i1").Exams.StudentsAsync(exam.Id));
        Assert.Single((await As("i1").Exams.ReportAsync(exam.Id)).Students);

        // Dekan ve bölüm başkanı: toplu sayılar var, öğrenci satırı (ad, numara, puan) yok.
        // Bölüm başkanı gönderilmemiş analizi hiç görmez (ne rapor ne genel bakış).
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => As("head1").Exams.ReportAsync(exam.Id))).Status);
        Assert.Empty((await new OverviewService(As("head1").Db, As("head1").Access, As("head1").Terms).GetAsync(null, null)).Courses.Where(c => c.Id == course).SelectMany(c => c.Exams));
        foreach (var who in new[] { "dean1" })
        {
            var s = As(who);
            var r = await s.Exams.ReportAsync(exam.Id);
            Assert.Equal(1, r.AttendedCount);
            Assert.Empty(r.Students);
            Assert.Empty(r.Absent!);
            Assert.Null(r.Exemplars);
            Assert.Empty(await s.Exams.StudentsAsync(exam.Id));
            Assert.Empty(await s.Exams.OpticRowsAsync(exam.Id));
            Assert.Empty(await s.Exams.MatchingAsync(exam.Id));
            Assert.Empty(await s.Courses.StudentsAsync(course));
        }

        AnalysisService Svc(string who) { var s = As(who); return new AnalysisService(s.Db, s.Access, s.Audit); }
        // Değerlendirme yazılmadan gönderilemez; yalnız dersin öğretim elemanı gönderir.
        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() => Svc("i1").SendAsync(exam.Id, null))).Status);
        await As("i1").Exams.SaveImprovementNoteAsync(exam.Id, new SaveImprovementNoteRequest("Soru 2 yeniden anlatılacak."));
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => Svc("head1").SendAsync(exam.Id, null))).Status);

        // Başkan eksik analizi ister; aynı talep ikinci kez açılmaz; başka bölümün başkanı/hocası isteyemez.
        await Svc("head1").RequestAsync(new CreateAnalysisRequest(course, ExamType.Final, "Final analizi eksik"));
        Assert.Equal(409, (await Assert.ThrowsAsync<AppException>(() => Svc("head1").RequestAsync(new CreateAnalysisRequest(course, ExamType.Final, null)))).Status);
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => Svc("dean1").RequestAsync(new CreateAnalysisRequest(course, null, null)))).Status);
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => Svc("i1").InboxAsync(null))).Status);
        var asked = await Svc("i1").ForCourseAsync(course);
        Assert.Equal("Final analizi eksik", Assert.Single(asked.OpenRequests).Note); // hoca ders sayfasında talebi görür

        // Vize analizinin gönderilmesi "yalnız final" talebini kapatmaz; başkanın gelen kutusunda gönderim görünür.
        await Svc("i1").SendAsync(exam.Id, "İncelemenize sunulur");
        var inbox = Assert.Single(await Svc("head1").InboxAsync("2026-2027"));
        Assert.Equal("İncelemenize sunulur", Assert.Single(inbox.Exams).SentNote);
        Assert.NotNull(inbox.Exams[0].SentAt);
        Assert.Single(inbox.OpenRequests);
        Assert.Contains(await Svc("dean1").InboxAsync("2026-2027"), x => x.CourseId == course); // dekan da görür (okuma)

        // Final gönderilince talep kapanır; kayıtlar başkanda görünür, öğrenci düzeyindeki kayıt yok.
        var fin = await As("i1").Courses.CreateExamAsync(course, new CreateExamRequest(ExamType.Final, ExamFormat.MultipleChoice));
        await As("i1").Exams.UploadAsync(fin.Id,
            new[] { new UploadedOptic("f.txt", Text($"{"CEVAP ANAHTARI",-24}AB\n{"ALI",-13}F{"233301001",-9} AB\n"), "A") },
            new[] { new UploadedFile("l.xlsx", ClassList(("233301001", "Ali Veli"))) });
        await As("i1").Exams.SaveQuestionOutcomesAsync(fin.Id, new SaveQuestionOutcomesRequest(new List<QuestionOutcomeDto>()));
        await As("i1").Exams.SaveImprovementNoteAsync(fin.Id, new SaveImprovementNoteRequest("Final notu."));
        await Svc("i1").SendAsync(fin.Id, null);
        Assert.Empty((await Svc("head1").InboxAsync("2026-2027"))[0].OpenRequests);
        var log = await As("head1").Audit.ListAsync(null);
        Assert.Contains(log, a => a.Action == "Analiz gönderildi");
        Assert.Contains(log, a => a.Action == "Analiz talep edildi");
        Assert.DoesNotContain(log, a => a.Action == "Puan düzeltme");
    }

}

public sealed class SeederTests : IDisposable
{
    readonly SqliteConnection conn = new("DataSource=:memory:");
    static readonly Seeder.Settings Demo = new(Demo: true);

    public void Dispose() => conn.Dispose();

    async Task<AppDbContext> EmptyDb()
    {
        conn.Open();
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options);
        await db.Database.EnsureCreatedAsync();
        return db;
    }

    [Fact]
    public async Task Without_demo_first_install_has_only_an_admin_with_a_random_password_to_change()
    {
        await using var db = await EmptyDb();
        var r = await Seeder.SeedAsync(db, new Seeder.Settings(Demo: false, AdminEmail: " Yonetici@Selcuk.edu.tr "));

        var admin = Assert.Single(await db.Users.ToListAsync());
        Assert.Equal(("yonetici@selcuk.edu.tr", UserRole.Admin, true), (admin.Email, admin.Role, admin.MustChangePassword));
        Assert.NotNull(r.GeneratedAdminPassword);
        Assert.NotEqual(Seeder.DemoPassword, r.GeneratedAdminPassword);
        Assert.True(AuthService.Verify(admin, r.GeneratedAdminPassword!));
        Assert.False(AuthService.Verify(admin, Seeder.DemoPassword));
        Assert.Empty(await db.Courses.ToListAsync());

        Assert.Null((await Seeder.SeedAsync(db, new Seeder.Settings(Demo: false))).GeneratedAdminPassword); // ikinci açılış: yeni admin yok
        Assert.Single(await db.Users.ToListAsync());
    }

    [Fact]
    public async Task Given_admin_password_must_be_strong_and_not_the_demo_one()
    {
        await using var db = await EmptyDb();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Seeder.SeedAsync(db, new Seeder.Settings(false, AdminPassword: "kisa1")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Seeder.SeedAsync(db, new Seeder.Settings(false, AdminPassword: Seeder.DemoPassword)));
        var r = await Seeder.SeedAsync(db, new Seeder.Settings(false, AdminPassword: "Guclu2026sifre"));
        Assert.Null(r.GeneratedAdminPassword); // verilen şifre günlüğe yazılmaz
        Assert.True(AuthService.Verify(await db.Users.SingleAsync(), "Guclu2026sifre"));
    }

    [Fact]
    public async Task Turning_demo_off_retires_demo_passwords_of_an_existing_install_but_keeps_changed_ones()
    {
        await using var db = await EmptyDb();
        await Seeder.SeedAsync(db, Demo);
        var dean = await db.Users.SingleAsync(u => u.Email == "dekan@selcuk.edu.tr");
        dean.PasswordHash = AuthService.Hash(dean, "KendiSifrem9"); // şifresini değiştirmiş
        await db.SaveChangesAsync();

        var r = await Seeder.SeedAsync(db, new Seeder.Settings(Demo: false));

        Assert.DoesNotContain("dekan@selcuk.edu.tr", r.RetiredDemoAccounts);
        Assert.Contains("admin@selcuk.edu.tr", r.RetiredDemoAccounts);
        Assert.All(await db.Users.ToListAsync(), u => Assert.False(AuthService.Verify(u, Seeder.DemoPassword)));
        Assert.True(AuthService.Verify(await db.Users.SingleAsync(u => u.Email == "dekan@selcuk.edu.tr"), "KendiSifrem9"));
        Assert.Empty((await Seeder.SeedAsync(db, new Seeder.Settings(Demo: false))).RetiredDemoAccounts); // tekrar açılışta iş yok
    }

    [Fact]
    public async Task Demo_seed_has_only_management_accounts_no_fake_instructors_or_courses()
    {
        await using var db = await EmptyDb();
        await Seeder.SeedAsync(db, Demo);
        await Seeder.SeedAsync(db, Demo);
        Assert.Equal(["admin@selcuk.edu.tr", "bolumbaskani@selcuk.edu.tr", "dekan@selcuk.edu.tr"], await db.Users.OrderBy(u => u.Email).Select(u => u.Email).ToListAsync());
        Assert.Empty(await db.Courses.ToListAsync());
        Assert.Equal(2, await db.Departments.CountAsync()); // Bologna aktarımı için yapı
    }
}

/// <summary>Testte Gemini yerine: verilen sonuçları döner, aldığı girdiyi saklar.</summary>
public class FakeExamAi : IExamAi
{
    public List<AiOutcomeSuggestion> Next = [];
    /// <summary>Verilirse ÖÇ önerisi turları sırayla bunları döner (iki bağımsız tur testi).</summary>
    public List<List<AiOutcomeSuggestion>>? Runs;
    int run;
    public List<AiKeyAnswer> NextKey = [];
    public List<AiImprovement> NextImprovements = [];
    public string LastStatistics = "";

    public Task<(string Model, List<AiImprovement> Suggestions)> SuggestImprovementsAsync(string examStatistics)
    {
        LastStatistics = examStatistics;
        return Task.FromResult(("sahte-model", NextImprovements));
    }
    public AiUsage TakeUsage() => new(100, 20, 5);
    public List<AiBookletMatch> NextBooklets = [];

    public Task<(string Model, List<AiBookletMatch> Matches)> MatchBookletsAsync(IReadOnlyList<(string Booklet, string ContentType, byte[] Data)> papers) =>
        Task.FromResult(("sahte-model", NextBooklets));
    public string NextEvaluation = "Sınav dengeli.";
    public string LastNote = "";

    public Task<(string Model, string Text)> EvaluateExamAsync(string examStatistics, string teacherNote)
    {
        (LastStatistics, LastNote) = (examStatistics, teacherNote);
        return Task.FromResult(("sahte-model", NextEvaluation));
    }
    public IReadOnlyList<int> LastQuestions = [];
    public string LastContentType = "", LastBooklet = "";
    public int LastCount;

    public Task<(string Model, List<AiKeyAnswer> Answers)> ReadAnswerKeyAsync(string contentType, byte[] document, string booklet, int questionCount)
    {
        (LastContentType, LastBooklet, LastCount) = (contentType, booklet, questionCount);
        return Task.FromResult(("sahte-model", NextKey));
    }

    public IReadOnlyList<string> LastExamples = [];

    public Task<(string Model, List<AiOutcomeSuggestion> Suggestions)> SuggestOutcomesAsync(
        string contentType, byte[] document, IReadOnlyList<(int OrderNo, string Description)> outcomes, IReadOnlyList<int> questionNos,
        IReadOnlyList<string> examples)
    {
        (LastContentType, LastQuestions, LastExamples) = (contentType, questionNos, examples);
        return Task.FromResult(("sahte-model", Runs is { Count: > 0 } r ? r[run++ % r.Count] : Next));
    }
}
