using Microsoft.EntityFrameworkCore;

namespace Broadcast.Infrastructure.Persistence;

public sealed class BroadcastDbContext(DbContextOptions<BroadcastDbContext> options)
    : AppDbContext(options);
