namespace SiteManagement.Infrastructure.GeneralMeetings;

/// <summary>
/// 19.12.2026: every legal-sounding sentence of the general assembly module in one place, so a lawyer can check them
/// together before they are relied on. The system reports these numbers; it never blocks a decision.
/// </summary>
public static class MeetingTexts
{
    public static readonly IReadOnlyList<string> DefaultAgenda =
    [
        "Açılış ve yoklama",
        "Toplantı başkanlık divanının seçimi",
        "Yönetici faaliyet raporunun okunması ve görüşülmesi",
        "Denetim raporunun okunması ve görüşülmesi",
        "Yöneticinin ibrası",
        "Denetçinin ibrası",
        "Yeni dönem işletme projesinin görüşülmesi ve karara bağlanması",
        "Yönetici ve denetçi seçimi",
        "Dilek ve temenniler",
        "Kapanış"
    ];

    public const string Board = "KAT MALİKLERİ KURULU";
    public const string DeliveryStatement =
        "Aşağıda adı geçen kat maliklerine, yukarıda bilgileri yazılı genel kurul toplantısına ait çağrı yazısı ve gündem, karşılarında belirtilen tarihte elden teslim edilmiştir.";
    public const string DeliveryNote = "Teslim alan kat malikinin kendisi değilse adı soyadı ile malike yakınlığı (eşi, çocuğu, kiracısı vb.) yazılır.";
    public const string CallClosing =
        "Toplantıya bizzat katılamayacak kat maliklerimizin, kendilerini temsil etmek üzere yazılı vekâletname ile bir vekil göndermeleri rica olunur.";
    public const string SecondMeetingLine = "İlk toplantıda yeter sayı sağlanamazsa ikinci toplantı aşağıdaki tarihte aynı gündemle yapılacaktır.";
    public const string SecondMeetingNoQuorum = "İkinci toplantıda yeter sayı aranmaz.";
    public const string QuorumByHeadsOnly = "Arsa payları girilmediği için yalnızca kişi sayısı hesaplanmıştır.";
    public const string ProxyBody =
        "Yukarıda bilgileri yazılı bağımsız bölümün kat maliki olarak, aşağıda tarihi yazılı genel kurul toplantısında ve gerekirse ikinci toplantıda beni temsil etmeye, gündem maddeleri hakkında oy kullanmaya ve tutanağı imzalamaya aşağıda adı yazılı kişiyi vekil tayin ettim.";
    public const string MinutesClosing = "İşbu tutanak toplantıda hazır bulunanlarca okunarak imza altına alınmıştır.";

    public static string KindText(SiteManagement.Domain.MeetingKind kind) =>
        kind == SiteManagement.Domain.MeetingKind.Extraordinary ? "Olağanüstü" : "Olağan";
}
