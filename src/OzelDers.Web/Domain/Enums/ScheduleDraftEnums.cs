namespace OzelDers.Web.Domain.Enums;

/// <summary>
/// Tek haftalık otomatik programlama taslağının yaşam döngüsü durumu (docs/06-otomatik-programlama.md, Faz 37–39).
/// </summary>
public enum ScheduleDraftStatus
{
    Draft = 0,
    Validated = 1,
    Approved = 2,
    Discarded = 3,
    Stale = 4
}

/// <summary>
/// Bir taslak ders satırının canlı takvime göre eylem türü (docs/05-mimari-veri-modeli.md, Faz 37–39).
/// </summary>
public enum ScheduleDraftLessonAction
{
    KeepFixed = 0,
    Move = 1,
    New = 2
}
