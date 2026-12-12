using Microsoft.EntityFrameworkCore;

namespace Gddd.Outbox;

/// <summary>Ánh xạ EF Core cho bảng outbox_event.</summary>
public static class OutboxModelBuilderExtensions
{
    /// <summary>
    /// Ánh xạ <see cref="OutboxMessage"/> vào <c>&lt;schema&gt;.outbox_event</c>. Gọi trong
    /// <c>OnModelCreating</c> của DbContext service, với schema của service đó (ví dụ "transaction").
    /// </summary>
    public static ModelBuilder ConfigureOutbox(this ModelBuilder modelBuilder, string schema)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        modelBuilder.Entity<OutboxMessage>(b =>
        {
            b.ToTable(OutboxDefaults.TableName, schema);
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();
            b.Property(e => e.EventName).HasColumnName("event_name").IsRequired();
            b.Property(e => e.EventVersion).HasColumnName("event_version").HasColumnType("smallint");
            b.Property(e => e.AggregateType).HasColumnName("aggregate_type").IsRequired();
            b.Property(e => e.AggregateId).HasColumnName("aggregate_id").IsRequired();
            b.Property(e => e.OccurredAt).HasColumnName("occurred_at").HasColumnType("timestamp with time zone");
            b.Property(e => e.ActorKind).HasColumnName("actor_kind").IsRequired();
            b.Property(e => e.ActorId).HasColumnName("actor_id");
            b.Property(e => e.ActorLabel).HasColumnName("actor_label").IsRequired();
            b.Property(e => e.RequestId).HasColumnName("request_id");
            b.Property(e => e.TraceParent).HasColumnName("traceparent");
            b.Property(e => e.Payload).HasColumnName("payload").HasColumnType("jsonb").IsRequired();
            b.Property(e => e.PublishedAt).HasColumnName("published_at").HasColumnType("timestamp with time zone");
            b.Property(e => e.PublishAttempts).HasColumnName("publish_attempts").HasColumnType("smallint");
            b.Property(e => e.LastError).HasColumnName("last_error");
            b.Property(e => e.CreatedAt).HasColumnName("created_at")
                .HasColumnType("timestamp with time zone")
                .ValueGeneratedOnAdd()
                .HasDefaultValueSql("now()");
        });
        return modelBuilder;
    }
}
