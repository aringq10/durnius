using Durnius.Web.Features.Multiplayer;
using Xunit;

namespace Durnius.Web.Tests.Features.Multiplayer;

public sealed class BuyInLedgerTests
{
    private static readonly Guid LobbyId = Guid.Parse("00000000-0000-0000-0000-0000000000bb");

    [Fact]
    public void ReserveIsIdempotentPerPlayerAndLobby()
    {
        var ledger = new BuyInLedger();

        Assert.True(ledger.TryReserve(LobbyId, 1, 25));
        Assert.False(ledger.TryReserve(LobbyId, 1, 25));
        Assert.True(ledger.TryReserve(LobbyId, 2, 25));
        Assert.True(ledger.TryReserve(Guid.NewGuid(), 1, 25));

        var payout = ledger.Settle(LobbyId, "Alice");
        Assert.Equal("Alice", payout!.WinnerUsername);
        Assert.Equal(50, payout.Amount);

        Assert.Null(ledger.Settle(LobbyId, "Alice"));
    }

    [Fact]
    public void ReleaseRefundsOnlyThatPlayer()
    {
        var ledger = new BuyInLedger();
        ledger.TryReserve(LobbyId, 1, 10);
        ledger.TryReserve(LobbyId, 2, 20);

        Assert.Equal(10, ledger.Release(LobbyId, 1));
        Assert.Equal(0, ledger.Release(LobbyId, 1));

        var payout = ledger.Settle(LobbyId, "Bob");
        Assert.Equal(20, payout!.Amount);
    }

    [Fact]
    public void RefundAllClearsPotAndReservations()
    {
        var ledger = new BuyInLedger();
        ledger.TryReserve(LobbyId, 1, 10);
        ledger.TryReserve(LobbyId, 2, 20);

        var refunds = ledger.RefundAll(LobbyId);
        Assert.Equal(10, refunds[1]);
        Assert.Equal(20, refunds[2]);
        Assert.Empty(ledger.RefundAll(LobbyId));

        Assert.Null(ledger.Settle(LobbyId, "Alice"));
        Assert.True(ledger.TryReserve(LobbyId, 1, 10));
    }

    [Fact]
    public void SettleWithoutWinnerDropsPot()
    {
        var ledger = new BuyInLedger();
        ledger.TryReserve(LobbyId, 1, 10);

        Assert.Null(ledger.Settle(LobbyId, null));
        Assert.Null(ledger.Settle(LobbyId, "Alice"));
    }
}
