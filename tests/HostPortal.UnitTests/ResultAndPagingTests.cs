using HostPortal.Common.Paging;
using HostPortal.Common.Results;

namespace HostPortal.UnitTests;

public class ResultAndPagingTests
{
    [Fact]
    public void Failure_carries_the_error_and_hides_the_value()
    {
        Result<int> result = Error.NotFound("X.NOT_FOUND", "missing");

        Assert.True(result.IsFailure);
        Assert.Equal("X.NOT_FOUND", result.Error.Code);
        Assert.Throws<InvalidOperationException>(() => result.Value);
    }

    [Fact]
    public async Task Map_and_bind_short_circuit_on_failure()
    {
        Result<int> ok = 2;
        Result<int> failed = Error.Conflict("X.CONFLICT", "nope");

        Assert.Equal(4, ok.Map(x => x * 2).Value);
        Assert.Equal("X.CONFLICT", failed.Map(x => x * 2).Error.Code);

        var calls = 0;
        var bound = await failed.BindAsync(x => { calls++; return Task.FromResult<Result<string>>(x.ToString()); });
        Assert.True(bound.IsFailure);
        Assert.Equal(0, calls);
    }

    [Theory]
    [InlineData(0, 0, 1, PageRequest.DefaultPageSize)]
    [InlineData(-5, 10, 1, 10)]
    [InlineData(3, 10_000, 3, PageRequest.MaxPageSize)]
    public void Page_requests_are_clamped(int page, int size, int expectedPage, int expectedSize)
    {
        var request = new PageRequest(page, size);
        Assert.Equal(expectedPage, request.Page);
        Assert.Equal(expectedSize, request.PageSize);
    }

    [Fact]
    public void Paging_counts_and_slices()
    {
        var result = Enumerable.Range(1, 42).AsQueryable().ToPagedResult(new PageRequest(3, 20));

        Assert.Equal([41, 42], result.Items);
        Assert.Equal(3, result.TotalPages);
        Assert.False(result.HasNext);
        Assert.True(result.HasPrevious);
    }
}
