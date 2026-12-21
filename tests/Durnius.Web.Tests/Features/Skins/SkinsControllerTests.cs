using System.Security.Claims;
using Durnius.Web.Common;
using Durnius.Web.Features.Skins;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Durnius.Web.Tests.Features.Skins;

public sealed class SkinsControllerTests
{
    private sealed class FakeSkinService : ISkinService
    {
        public Func<int, CancellationToken, Task<IReadOnlyList<SkinDto>>>? OnGet { get; init; }
        public Func<int, int, CancellationToken, Task<ServiceResult<SkinDto, SkinError>>>? OnBuy { get; init; }
        public Func<int, int, CancellationToken, Task<ServiceResult<SkinDto, SkinError>>>? OnEquip { get; init; }
        public Func<int, CancellationToken, Task<ServiceResult<bool, SkinError>>>? OnUnequip { get; init; }

        public Task<IReadOnlyList<SkinDto>> GetSkinsAsync(int userId, CancellationToken cancellationToken = default)
            => OnGet!(userId, cancellationToken);

        public Task<ServiceResult<SkinDto, SkinError>> BuyAsync(int userId, int skinId, CancellationToken cancellationToken = default)
            => OnBuy!(userId, skinId, cancellationToken);

        public Task<ServiceResult<SkinDto, SkinError>> EquipAsync(int userId, int skinId, CancellationToken cancellationToken = default)
            => OnEquip!(userId, skinId, cancellationToken);

        public Task<ServiceResult<bool, SkinError>> UnequipAsync(int userId, CancellationToken cancellationToken = default)
            => OnUnequip!(userId, cancellationToken);
    }

    private static SkinsController NewController(ISkinService service, string? userId = "7")
    {
        var controller = new SkinsController(service);
        var http = new DefaultHttpContext();
        if (userId is not null)
        {
            http.User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, userId)
            ], "test"));
        }
        controller.ControllerContext = new ControllerContext { HttpContext = http };
        return controller;
    }

    [Fact]
    public async Task Get_ReturnsUnauthorizedWhenUserIdMissing()
    {
        var controller = NewController(new FakeSkinService(), userId: null);
        var result = await controller.Get(CancellationToken.None);
        Assert.IsType<UnauthorizedResult>(result);
    }

    [Fact]
    public async Task Get_ReturnsSkinsForUser()
    {
        var expected = new List<SkinDto> { new(1, "Red", 10, true, false) };
        var service = new FakeSkinService
        {
            OnGet = (userId, _) =>
            {
                Assert.Equal(7, userId);
                return Task.FromResult<IReadOnlyList<SkinDto>>(expected);
            }
        };
        var controller = NewController(service);

        var result = await controller.Get(CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Same(expected, ok.Value);
    }

    [Fact]
    public async Task Buy_ReturnsUnauthorizedWhenUserIdInvalid()
    {
        var controller = NewController(new FakeSkinService(), userId: "not-an-int");
        var result = await controller.Buy(1, CancellationToken.None);
        Assert.IsType<UnauthorizedResult>(result);
    }

    [Fact]
    public async Task Buy_ReturnsOkOnSuccess()
    {
        var dto = new SkinDto(2, "Blue", 20, true, false);
        var service = new FakeSkinService
        {
            OnBuy = (userId, skinId, _) =>
            {
                Assert.Equal(7, userId);
                Assert.Equal(2, skinId);
                return Task.FromResult(ServiceResult<SkinDto, SkinError>.Success(dto));
            }
        };
        var controller = NewController(service);

        var result = await controller.Buy(2, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Equal(dto, ok.Value);
    }

    [Theory]
    [InlineData(SkinError.SkinNotFound, StatusCodes.Status404NotFound)]
    [InlineData(SkinError.UserNotFound, StatusCodes.Status404NotFound)]
    [InlineData(SkinError.AlreadyOwned, StatusCodes.Status409Conflict)]
    [InlineData(SkinError.NotOwned, StatusCodes.Status409Conflict)]
    [InlineData(SkinError.InsufficientGold, StatusCodes.Status402PaymentRequired)]
    public async Task Buy_MapsErrorsToStatusCodes(SkinError error, int expectedStatus)
    {
        var service = new FakeSkinService
        {
            OnBuy = (_, _, _) => Task.FromResult(
                ServiceResult<SkinDto, SkinError>.Failure(error, ["msg"]))
        };
        var controller = NewController(service);

        var result = await controller.Buy(1, CancellationToken.None);

        var objectResult = Assert.IsAssignableFrom<ObjectResult>(result);
        Assert.Equal(expectedStatus, objectResult.StatusCode);
    }

    [Fact]
    public async Task Equip_ReturnsUnauthorizedWhenUserIdMissing()
    {
        var controller = NewController(new FakeSkinService(), userId: null);
        var result = await controller.Equip(1, CancellationToken.None);
        Assert.IsType<UnauthorizedResult>(result);
    }

    [Fact]
    public async Task Equip_ReturnsOkOnSuccess()
    {
        var dto = new SkinDto(3, "Green", 30, true, true);
        var service = new FakeSkinService
        {
            OnEquip = (userId, skinId, _) =>
            {
                Assert.Equal(7, userId);
                Assert.Equal(3, skinId);
                return Task.FromResult(ServiceResult<SkinDto, SkinError>.Success(dto));
            }
        };
        var controller = NewController(service);

        var result = await controller.Equip(3, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Equal(dto, ok.Value);
    }

    [Fact]
    public async Task Unequip_ReturnsUnauthorizedWhenUserIdMissing()
    {
        var controller = NewController(new FakeSkinService(), userId: null);
        var result = await controller.Unequip(CancellationToken.None);
        Assert.IsType<UnauthorizedResult>(result);
    }

    [Fact]
    public async Task Unequip_ReturnsNoContentOnSuccess()
    {
        var service = new FakeSkinService
        {
            OnUnequip = (userId, _) =>
            {
                Assert.Equal(7, userId);
                return Task.FromResult(ServiceResult<bool, SkinError>.Success(true));
            }
        };
        var controller = NewController(service);

        var result = await controller.Unequip(CancellationToken.None);

        Assert.IsType<NoContentResult>(result);
    }

    [Fact]
    public async Task Unequip_MapsErrorToStatusCode()
    {
        var service = new FakeSkinService
        {
            OnUnequip = (_, _) => Task.FromResult(
                ServiceResult<bool, SkinError>.Failure(SkinError.UserNotFound, ["missing"]))
        };
        var controller = NewController(service);

        var result = await controller.Unequip(CancellationToken.None);

        var objectResult = Assert.IsAssignableFrom<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status404NotFound, objectResult.StatusCode);
    }
}
