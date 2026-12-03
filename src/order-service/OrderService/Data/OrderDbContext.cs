using Microsoft.EntityFrameworkCore;
using OrderService.Models;

namespace OrderService.Data;

public sealed class OrderDbContext(DbContextOptions<OrderDbContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();
    public DbSet<ProcessedMessage> ProcessedMessages => Set<ProcessedMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Order>().ToTable("orders").HasKey(x => x.Id);
        modelBuilder.Entity<Order>().Property(x => x.Product).HasColumnName("product");
        modelBuilder.Entity<Order>().Property(x => x.Quantity).HasColumnName("quantity");
        modelBuilder.Entity<Order>().Property(x => x.CreatedAt).HasColumnName("created_at");
        modelBuilder.Entity<Order>().Property(x => x.UpdatedAt).HasColumnName("updated_at");
        modelBuilder.Entity<Order>().Property(x => x.Id).HasColumnName("id");

        modelBuilder.Entity<IdempotencyRecord>().ToTable("idempotency_records").HasKey(x => x.Key);
        modelBuilder.Entity<IdempotencyRecord>().Property(x => x.Key).HasColumnName("key");
        modelBuilder.Entity<IdempotencyRecord>().Property(x => x.OrderId).HasColumnName("order_id");
        modelBuilder.Entity<IdempotencyRecord>().Property(x => x.ResponseJson).HasColumnName("response_json");
        modelBuilder.Entity<IdempotencyRecord>().Property(x => x.CreatedAt).HasColumnName("created_at");

        modelBuilder.Entity<ProcessedMessage>().ToTable("processed_messages").HasKey(x => new { x.ConsumerName, x.MessageId });
        modelBuilder.Entity<ProcessedMessage>().Property(x => x.ConsumerName).HasColumnName("consumer_name");
        modelBuilder.Entity<ProcessedMessage>().Property(x => x.MessageId).HasColumnName("message_id");
        modelBuilder.Entity<ProcessedMessage>().Property(x => x.ProcessedAt).HasColumnName("processed_at");
    }
}
