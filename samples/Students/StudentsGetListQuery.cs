using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Students;

public sealed record StudentsGetListQuery(
    string? SortOrder = null,
    string? CurrentFilter = null,
    string? SearchString = null,
    int? Page = null) : IRequest<StudentPage>;

public sealed record StudentPage(
    IReadOnlyList<Student> Rows, int Total, int Page, string? Filter, string? SortOrder);

public sealed class StudentsGetListHandler(SchoolContext db)
    : IRequestHandler<StudentsGetListQuery, StudentPage>
{
    private const int PageSize = 3;

    public async Task<StudentPage> Handle(
        StudentsGetListQuery query, CancellationToken ct)
    {
        var filter = query.SearchString ?? query.CurrentFilter;
        var page = query.SearchString is null ? Math.Max(1, query.Page ?? 1) : 1;
        var students = db.Students.AsNoTracking();

        if (!string.IsNullOrEmpty(filter))
        {
            students = students.Where(s =>
                s.LastName.Contains(filter) || s.FirstMidName.Contains(filter));
        }

        var sorted = query.SortOrder switch
        {
            "name_desc" => students.OrderByDescending(s => s.LastName),
            "Date" => students.OrderBy(s => s.EnrollmentDate),
            "date_desc" => students.OrderByDescending(s => s.EnrollmentDate),
            _ => students.OrderBy(s => s.LastName)
        };

        var total = await students.CountAsync(ct);
        var offset = (int)Math.Min((page - 1L) * PageSize, total);
        var rows = await sorted.ThenBy(s => s.Id)
            .Skip(offset).Take(PageSize)
            .ToListAsync(ct);

        return new StudentPage(rows, total, page, filter, query.SortOrder);
    }
}
