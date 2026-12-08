using Microsoft.EntityFrameworkCore;

namespace Rawnaq.Infrastructure.Persistence;

public sealed class RawnaqDbContext(DbContextOptions<RawnaqDbContext> options) : DbContext(options);
