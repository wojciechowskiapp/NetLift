using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Students;

public sealed class StudentsTests : IAsyncLifetime
{
    private readonly ServiceProvider _services = new ServiceCollection()
        .AddDbContext<SchoolContext>(options => options.UseSqlite("Data Source=:memory:"))
        .AddMediatR(config => config.RegisterServicesFromAssemblyContaining<StudentsGetListHandler>())
        .BuildServiceProvider();

    public async Task InitializeAsync()
    {
        var db = _services.GetRequiredService<SchoolContext>();
        await db.Database.OpenConnectionAsync(); // Keep the in-memory database alive for this test.
        await db.Database.EnsureCreatedAsync();
        db.Students.AddRange(
            Enroll(1, "Amy", "Adams", 4),
            Enroll(2, "Ben", "Baker", 1),
            Enroll(3, "Jane", "Cole", 5),
            Enroll(4, "Ann", "Cole", 2),
            Enroll(5, "Cole", "Dunn", 3));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
    }

    public Task DisposeAsync() => _services.DisposeAsync().AsTask();

    [Fact]
    public async Task SameSurnameAcrossPages_KeepsBothStudentsInIdOrder()
    {
        var first = await ReadPage(new());
        var second = await ReadPage(new(Page: 2));
        Assert.Equal(new[] { 1, 2, 3 }, first.Rows.Select(s => s.Id));
        Assert.Equal(new[] { 4, 5 }, second.Rows.Select(s => s.Id));
        Assert.Equal(5, second.Total);
    }

    [Fact]
    public async Task NewSearch_ResetsPageAndMatchesEitherName()
    {
        var page = await ReadPage(new(CurrentFilter: "Baker", SearchString: "Cole", Page: 2));
        Assert.Equal(1, page.Page);
        Assert.Equal("Cole", page.Filter);
        Assert.Equal(3, page.Total);
        Assert.Equal(new[] { 3, 4, 5 }, page.Rows.Select(s => s.Id));
    }

    [Fact]
    public async Task NextPage_RetainsExistingFilter()
    {
        var page = await ReadPage(new(CurrentFilter: "e", Page: 2));
        Assert.Equal(4, page.Total);
        Assert.Equal(5, Assert.Single(page.Rows).Id);
    }

    [Theory]
    [InlineData("Date", 2, 4, 5)]
    [InlineData("date_desc", 3, 1, 5)]
    [InlineData("name_desc", 5, 3, 4)]
    public async Task Sort_AppliesBeforePaging(string sort, params int[] expected)
    {
        var page = await ReadPage(new(SortOrder: sort));
        Assert.Equal(expected, page.Rows.Select(s => s.Id));
    }

    [Fact]
    public async Task CancelledRequest_DoesNotReturnAView()
    {
        var ct = new CancellationToken(canceled: true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ReadPage(new(), ct));
    }

    private async Task<StudentPage> ReadPage(StudentsGetListQuery query, CancellationToken ct = default)
    {
        using var controller = new StudentsController(_services.GetRequiredService<ISender>());
        var view = Assert.IsType<ViewResult>(await controller.Index(query, ct));
        return Assert.IsType<StudentPage>(view.Model);
    }

    private static Student Enroll(int id, string first, string last, int day) =>
        new() { Id = id, FirstMidName = first, LastName = last, EnrollmentDate = new DateTime(2026, 9, day) };
}
