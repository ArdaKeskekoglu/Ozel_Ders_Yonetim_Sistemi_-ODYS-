using OzelDers.Web.Services.Abstractions;
using OzelDers.Web.ViewModels.Navigation;

namespace OzelDers.Web.Services;

/// <summary>
/// Kullanılabilir sayfaları bağlantı, gelecekteki modülleri pasif öğe olarak gösterir.
/// Ders türü yönetimine Profil üzerinden erişilir.
/// </summary>
public class NavigationService : INavigationService
{
    private static readonly HashSet<string> LessonHistoryActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "LessonHistory"
    };

    private static readonly HashSet<string> PaymentActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "Receivables",
        "PaymentHistory",
        "PaymentDetails",
        "StudentBatchPayment"
    };

    public IReadOnlyList<NavigationItemViewModel> GetSidebarItems(string? currentController, string? currentAction)
    {
        var items = new (string Key, string Title, string Controller, string Action, string IconText, string? BadgeText)[]
        {
            ("dashboard", "Ana Sayfa", "Home", "Index", "⌂", null),
            ("students", "Öğrenciler", "Students", "Index", "👥", null),
            ("schedule", "Ders Programı", "Schedule", "Index", "📅", null),
            ("lessons", "Ders Geçmişi", "Schedule", "LessonHistory", "◷", null),
            ("payments", "Ödemeler", "Schedule", "PaymentHistory", "▣", null),
            ("reports", "Raporlar", "Reports", "Index", "▥", "Yakında")
        };

        return items.Select(item => new NavigationItemViewModel
        {
            Key = item.Key,
            Title = item.Title,
            Controller = item.Controller,
            Action = item.Action,
            IconText = item.IconText,
            BadgeText = item.BadgeText,
            IsActive = item.BadgeText is null && IsRouteMatch(item.Key, item.Controller, item.Action, currentController, currentAction)
        }).ToList();
    }

    public IReadOnlyList<NavigationItemViewModel> GetTopbarItems(string? currentController, string? currentAction)
    {
        var items = new (string Key, string Title, string Controller, string Action, string IconText, string? BadgeText)[]
        {
            ("notifications", "Bildirimler", "Notifications", "Index", "♧", "Yakında"),
            ("profile", "Profil", "Account", "Profile", "👤", null),
            ("settings", "Ayarlar", "Settings", "Index", "⚙", "Yakında")
        };

        return items.Select(item => new NavigationItemViewModel
        {
            Key = item.Key,
            Title = item.Title,
            Controller = item.Controller,
            Action = item.Action,
            IconText = item.IconText,
            BadgeText = item.BadgeText,
            IsActive = item.BadgeText is null && IsRouteMatch(item.Key, item.Controller, item.Action, currentController, currentAction)
        }).ToList();
    }

    private static bool IsRouteMatch(
        string itemKey,
        string itemController,
        string itemAction,
        string? currentController,
        string? currentAction)
    {
        if (string.IsNullOrWhiteSpace(currentController))
        {
            return false;
        }

        if (string.Equals(itemKey, "students", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(currentController, "StudentSubjects", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(itemKey, "profile", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(currentController, "Subjects", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.Equals(itemController, currentController, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.Equals(itemController, "Schedule", StringComparison.OrdinalIgnoreCase))
        {
            var action = currentAction ?? string.Empty;

            if (string.Equals(itemKey, "lessons", StringComparison.OrdinalIgnoreCase))
            {
                return LessonHistoryActions.Contains(action);
            }

            if (string.Equals(itemKey, "payments", StringComparison.OrdinalIgnoreCase))
            {
                return PaymentActions.Contains(action);
            }

            if (string.Equals(itemKey, "schedule", StringComparison.OrdinalIgnoreCase))
            {
                return !LessonHistoryActions.Contains(action) && !PaymentActions.Contains(action);
            }
        }

        if (string.Equals(itemController, "Home", StringComparison.OrdinalIgnoreCase))
        {
            return string.IsNullOrWhiteSpace(currentAction) ||
                   string.Equals(itemAction, currentAction, StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }
}
