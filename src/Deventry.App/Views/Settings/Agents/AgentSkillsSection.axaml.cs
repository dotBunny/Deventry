using Avalonia.Controls;
using Avalonia.Threading;

namespace Deventry.App.Views.Settings;

public partial class AgentSkillsSection : UserControl
{
    public AgentSkillsSection()
    {
        InitializeComponent();
        ConfirmationBox.PropertyChanged += (_, args) =>
        {
            if (args.Property == IsVisibleProperty && ConfirmationBox.IsVisible)
            {
                Dispatcher.UIThread.Post(() => ConfirmationBox.BringIntoView(), DispatcherPriority.Loaded);
            }
        };
    }
}
