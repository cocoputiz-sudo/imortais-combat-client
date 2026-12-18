using StatisticsAnalysisTool.Network.Manager;
using StatisticsAnalysisTool.Network.Operations.Responses;
using System.Threading.Tasks;

namespace StatisticsAnalysisTool.Network.Handler;

public class AuctionGetOffersResponseHandler(TrackingController trackingController) : ResponsePacketHandler<AuctionGetOffersResponse>((int) OperationCodes.AuctionGetOffers)
{
    protected override async Task OnActionAsync(AuctionGetOffersResponse value)
    {
        StatisticsAnalysisTool.Imortais.PrivateMarketCapture.Observe(value.AuctionEntries, "sell");
        trackingController.MarketController.AddOffers(value.AuctionEntries);
        trackingController.MarketController.UpdateSellOrderMarketData(value.AuctionEntries);
        await Task.CompletedTask;
    }
}