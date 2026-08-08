using System.Windows.Controls;
using SteamToolkit.ViewModels;

namespace SteamToolkit.Views;

public partial class GamesView : UserControl
{
    private GamesPageViewModel? _subscribed;

    public GamesView()
    {
        InitializeComponent();

        // Focus is a view concern, so the view model raises an event rather than holding a
        // reference to the TextBox. DataContext arrives after construction, and this view is
        // reused across navigations, so the old subscription has to be dropped each time.
        DataContextChanged += (_, e) =>
        {
            if (_subscribed is not null) _subscribed.SearchFocusRequested -= FocusSearch;

            _subscribed = e.NewValue as GamesPageViewModel;
            if (_subscribed is not null) _subscribed.SearchFocusRequested += FocusSearch;
        };

        Unloaded += (_, _) =>
        {
            if (_subscribed is null) return;

            _subscribed.SearchFocusRequested -= FocusSearch;
            _subscribed = null;
        };
    }

    private void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }
}
