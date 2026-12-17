using StatisticsAnalysisTool.Network.Manager;
using StatisticsAnalysisTool.Network.Operations.Responses;
using System.Threading.Tasks;

namespace StatisticsAnalysisTool.Network.Handler;

public class AuctionGetRequestsResponseHandler : ResponsePacketHandler<AuctionGetRequests>
{
    private readonly TrackingController _trackingController;

    public AuctionGetRequestsResponseHandler(TrackingController trackingController) : base((int) OperationCodes.AuctionGetRequests)
    {
        _trackingController = trackingController;
    }

    protected override async Task OnActionAsync(AuctionGetRequests value)
    {
        StatisticsAnalysisTool.Imortais.PrivateMarketCapture.Observe(_trackingController, value.AuctionEntries, "buy");
        _trackingController.MarketController.AddBuyOrders(value.AuctionEntries);
        _trackingController.MarketController.UpdateBuyOrderMarketData(value.AuctionEntries);
        await Task.CompletedTask;
    }
}