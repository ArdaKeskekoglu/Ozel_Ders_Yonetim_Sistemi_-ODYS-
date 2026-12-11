using OzelDers.Web.Services;

namespace OzelDers.UnitTests;

public class NavigationServiceTests
{
    [Fact]
    public void GetSidebarItems_ReturnsAvailableAndUpcomingModulesInExpectedOrder()
    {
        var service = new NavigationService();

        var items = service.GetSidebarItems("Home", "Index");

        Assert.Equal(
            new[]
            {
                "Ana Sayfa",
                "Öğrenciler",
                "Ders Programı",
                "Ders Geçmişi",
                "Ödemeler",
                "Raporlar"
            },
            items.Select(i => i.Title).ToArray());

        Assert.DoesNotContain(items, i => i.Key == "subjects");

        // Ana Sayfa, Öğrenciler, Ders Programı, Ders Geçmişi ve Ödemeler aktif olmalı
        Assert.All(items.Take(5), i => Assert.Null(i.BadgeText));

        var lessonsItem = Assert.Single(items, i => i.Key == "lessons");
        Assert.Equal("Schedule", lessonsItem.Controller);
        Assert.Equal("LessonHistory", lessonsItem.Action);

        var paymentsItem = Assert.Single(items, i => i.Key == "payments");
        Assert.Equal("Schedule", paymentsItem.Controller);
        Assert.Equal("PaymentHistory", paymentsItem.Action);

        // Yalnızca Raporlar henüz Yakında durumunda kalmalı (Faz 40-42)
        var reportsItem = Assert.Single(items.Skip(5));
        Assert.Equal("reports", reportsItem.Key);
        Assert.Equal("Yakında", reportsItem.BadgeText);
        Assert.False(reportsItem.IsActive);
    }

    [Fact]
    public void GetSidebarItems_MarksMatchingControllerAsActive()
    {
        var service = new NavigationService();

        var items = service.GetSidebarItems("Students", "Details");

        var activeItems = items.Where(i => i.IsActive).ToList();
        var singleActive = Assert.Single(activeItems);
        Assert.Equal("students", singleActive.Key);
    }

    [Theory]
    [InlineData("Index", "schedule")]
    [InlineData("Details", "schedule")]
    [InlineData("PendingAttendance", "schedule")]
    [InlineData("LessonHistory", "lessons")]
    [InlineData("Receivables", "payments")]
    [InlineData("PaymentHistory", "payments")]
    [InlineData("PaymentDetails", "payments")]
    [InlineData("StudentBatchPayment", "payments")]
    public void GetSidebarItems_DistinguishesScheduleLessonsAndPaymentsActions(string actionName, string expectedActiveKey)
    {
        var service = new NavigationService();

        var items = service.GetSidebarItems("Schedule", actionName);

        var singleActive = Assert.Single(items, i => i.IsActive);
        Assert.Equal(expectedActiveKey, singleActive.Key);
    }

    [Fact]
    public void GetTopbarItems_ShowsProfileAndUpcomingModules()
    {
        var service = new NavigationService();

        var items = service.GetTopbarItems("Subjects", "Index");

        Assert.Equal(
            new[] { "Bildirimler", "Profil", "Ayarlar" },
            items.Select(i => i.Title).ToArray());

        var active = Assert.Single(items, i => i.IsActive);
        Assert.Equal("profile", active.Key);
        Assert.Null(active.BadgeText);
        Assert.All(items.Where(i => i.Key != "profile"), i => Assert.Equal("Yakında", i.BadgeText));
    }

    [Fact]
    public void GetSidebarItems_MarksStudentSubjectsAsStudents()
    {
        var service = new NavigationService();

        var items = service.GetSidebarItems("StudentSubjects", "Edit");

        Assert.Equal("students", Assert.Single(items, item => item.IsActive).Key);
    }
}
