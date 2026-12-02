using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using SteamAuthentication.Models;
using TradeOnSda.Data;

namespace TradeOnSda.Windows.Confirmations;

public partial class ConfirmationsWindow : Window
{
    public ConfirmationsWindow(SdaConfirmation[] sdaConfirmations, SdaWithCredentials account)
    {
        InitializeComponent();
#if DEBUG
        this.AttachDevTools();
#endif

        DataContext = new ConfirmationsWindowViewModel(sdaConfirmations, account, this);
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }
}