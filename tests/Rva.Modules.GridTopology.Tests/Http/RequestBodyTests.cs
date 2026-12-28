using System.Text;
using Microsoft.AspNetCore.Http;
using Rva.Modules.GridTopology.Contracts;
using Rva.Modules.GridTopology.Features.ChangeAssetLifecycle;
using Rva.Modules.GridTopology.Features.RegisterAsset;
using Rva.Modules.GridTopology.Http;
using Rva.SharedKernel.Results;

namespace Rva.Modules.GridTopology.Tests.Http;

/// <summary>E-18, Y8: a body that cannot be read is Validation <see cref="GridTopologyErrors.RequestBodyInvalid"/>, never an exception.</summary>
public class RequestBodyTests
{
    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{\"code\": ")]
    [InlineData("{code: \"A\"}")]
    [InlineData("[1, 2, 3]")]
    [InlineData("\"A\"")]
    [InlineData("{\"code\": \"A\",}")]
    [InlineData("{\"code\": 5}")]
    [InlineData("{\"code\": [\"A\"]}")]
    [InlineData("{\"ratedKva\": \"5\"}")]          // a number as a string is the wrong type
    [InlineData("{\"ratedKva\": true}")]
    [InlineData("{\"ratedKva\": NaN}")]
    [InlineData("{\"ratedKva\": \"NaN\"}")]
    [InlineData("{\"ratedKva\": \"Infinity\"}")]
    [InlineData("{\"ratedKva\": -Infinity}")]
    [InlineData("{\"components\": {\"technologyType\": \"bess\"}}")]
    [InlineData("{\"components\": [{\"unitCount\": 1.5}]}")]
    [InlineData("{\"components\": [{\"ratedKw\": \"NaN\"}]}")]
    public async Task An_unreadable_registration_body_is_RequestBodyInvalid(string json)
    {
        var result = await ReadAsync<RegisterAssetRequest>(json);

        Assert.Equal((ErrorKind.Validation, GridTopologyErrors.RequestBodyInvalid), (result.Error.Kind, result.Error.Code));
        Assert.DoesNotContain("System.", result.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Rva.", result.Error.Message, StringComparison.Ordinal);
    }

    // A number too large for a double reads as infinity; the registration checks reject it as a rating, never a 500.
    [Fact]
    public async Task A_rating_that_overflows_reads_as_infinity_and_fails_the_rating_check()
    {
        var result = await ReadAsync<RegisterAssetRequest>("""{"code": "A", "premiseCode": "P", "interconnectionType": "btm", "ratedPMinKw": -5, "ratedPMaxKw": 5, "ratedKva": 1e400}""");

        var error = RegisterAssetValidation.Validate(result.Value).Error;
        Assert.Equal((ErrorKind.Validation, GridTopologyErrors.AssetRatingsInvalid), (error.Kind, error.Code));
        Assert.Contains("ratedKva", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_readable_body_binds_camelCase_members_and_leaves_missing_ones_null()
    {
        var result = await ReadAsync<ChangeAssetLifecycleRequest>("""{"state": "commissioned", "inServiceDate": "2025-03-01", "extra": 1}""");

        Assert.Equal(new ChangeAssetLifecycleRequest("commissioned", "2025-03-01", null, null), result.Value);
    }

    [Fact]
    public async Task An_empty_object_binds_with_every_member_null()
    {
        var result = await ReadAsync<RegisterAssetRequest>("{}");

        Assert.Null(result.Value.Code);
        Assert.Null(result.Value.Components);
    }

    private static Task<Result<T>> ReadAsync<T>(string json) where T : class
    {
        var context = new DefaultHttpContext();
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return RequestBody.ReadAsync<T>(context.Request, TestContext.Current.CancellationToken);
    }
}
