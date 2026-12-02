using Avalonia.Controls;
using SteamAuthentication.Models;
using TradeOnSda.Data;
using TradeOnSda.ViewModels;
using TradeOnSda.Views.Confirmations;

namespace TradeOnSda.Windows.Confirmations;

public class ConfirmationsWindowViewModel : ViewModelBase
{
    public ConfirmationsViewModel ConfirmationsViewModel { get; }

    public ConfirmationsWindowViewModel(SdaConfirmation[] sdaConfirmations, SdaWithCredentials account, Window ownerWindow)
    {
        ConfirmationsViewModel = new ConfirmationsViewModel(sdaConfirmations, account, ownerWindow);
    }

    public ConfirmationsWindowViewModel()
    {
        ConfirmationsViewModel = null!;
    }
}