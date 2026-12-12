namespace Gddd.Outbox;

/// <summary>Loại tác nhân, cùng miền giá trị với outbox_event.actor_kind (chk_outbox_actor_kind).</summary>
public enum ActorKind
{
    /// <summary>officer</summary>
    Officer,

    /// <summary>citizen</summary>
    Citizen,

    /// <summary>system</summary>
    System,

    /// <summary>unknown</summary>
    Unknown,
}

/// <summary>Ai gây ra sự kiện (vỏ sự kiện, trường actor; outbox_event.actor_kind, actor_id, actor_label).</summary>
public sealed record EventActor
{
    private EventActor(ActorKind kind, Guid? id, string label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        Kind = kind;
        Id = id;
        Label = label;
    }

    /// <summary>Loại tác nhân.</summary>
    public ActorKind Kind { get; }

    /// <summary>officer.id hoặc citizen.id; null với system và unknown.</summary>
    public Guid? Id { get; }

    /// <summary>Nhãn hiển thị. Với công dân chỉ là dạng đã che một phần (QT-E3).</summary>
    public string Label { get; }

    /// <summary>Cán bộ.</summary>
    public static EventActor Officer(Guid officerId, string label) => new(ActorKind.Officer, RequireId(officerId), label);

    /// <summary>Công dân; <paramref name="maskedLabel"/> phải là dạng đã che, không phải họ tên đầy đủ.</summary>
    public static EventActor Citizen(Guid citizenId, string maskedLabel) => new(ActorKind.Citizen, RequireId(citizenId), maskedLabel);

    /// <summary>Tiến trình nền của sàn (tài khoản dịch vụ); nhãn là tên tiến trình.</summary>
    public static EventActor System(string processName) => new(ActorKind.System, null, processName);

    /// <summary>Không xác định được tác nhân.</summary>
    public static EventActor Unknown(string label = "unknown") => new(ActorKind.Unknown, null, label);

    /// <summary>Giá trị text ghi vào cột actor_kind.</summary>
    public string KindText => ToText(Kind);

    internal static string ToText(ActorKind kind) => kind switch
    {
        ActorKind.Officer => "officer",
        ActorKind.Citizen => "citizen",
        ActorKind.System => "system",
        ActorKind.Unknown => "unknown",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static Guid RequireId(Guid id) =>
        id == Guid.Empty ? throw new ArgumentException("Mã tác nhân không được rỗng.", nameof(id)) : id;
}
