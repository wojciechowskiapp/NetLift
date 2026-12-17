using Microsoft.EntityFrameworkCore;

namespace Students;

public sealed class SchoolContext(DbContextOptions<SchoolContext> options) : DbContext(options)
{
    public DbSet<Student> Students => Set<Student>();
}

public sealed class Student
{
    public int Id { get; set; }
    public required string FirstMidName { get; set; }
    public required string LastName { get; set; }
    public DateTime EnrollmentDate { get; set; }
}
