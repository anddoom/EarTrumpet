using EarTrumpet.DataModel.Browser;
using EarTrumpet.UI.Helpers;
using System;
using System.Windows.Input;

namespace EarTrumpet.UI.ViewModels
{
    public class EarTrumpetCommunitySettingsPageViewModel : SettingsPageViewModel
    {
        private readonly AppSettings _settings;
        private string _browserBridgePortText;

        public bool UseLogarithmicVolume
        {
            get => _settings.UseLogarithmicVolume;
            set => _settings.UseLogarithmicVolume = value;
        }

        public string BrowserBridgePortText
        {
            get => _browserBridgePortText;
            set
            {
                if (_browserBridgePortText != value)
                {
                    _browserBridgePortText = value;
                    RaisePropertyChanged(nameof(BrowserBridgePortText));
                }
            }
        }

        public string BrowserBridgeStatus => BrowserTabBridgeService.Current.StatusMessage;
        public bool HasBrowserBridgeError => BrowserTabBridgeService.Current.HasError;
        public ICommand ApplyBrowserBridgePortCommand { get; }

        public EarTrumpetCommunitySettingsPageViewModel(AppSettings settings) : base(null)
        {
            _settings = settings;
            Title = Properties.Resources.CommunitySettingsPageText;
            Glyph = "\xE902";

            _browserBridgePortText = _settings.BrowserBridgePort.ToString();
            ApplyBrowserBridgePortCommand = new RelayCommand(ApplyBrowserBridgePort);
            BrowserTabBridgeService.Current.StatusChanged += OnBridgeStatusChanged;
        }

        ~EarTrumpetCommunitySettingsPageViewModel()
        {
            BrowserTabBridgeService.Current.StatusChanged -= OnBridgeStatusChanged;
        }

        private void OnBridgeStatusChanged(object sender, EventArgs e)
        {
            RaisePropertyChanged(nameof(BrowserBridgeStatus));
            RaisePropertyChanged(nameof(HasBrowserBridgeError));
        }

        private void ApplyBrowserBridgePort()
        {
            if (!int.TryParse(_browserBridgePortText, out var port))
            {
                BrowserTabBridgeService.Current.Restart(-1, out _);
                RaisePropertyChanged(nameof(BrowserBridgeStatus));
                RaisePropertyChanged(nameof(HasBrowserBridgeError));
                return;
            }

            if (BrowserTabBridgeService.Current.Restart(port, out _))
            {
                _settings.BrowserBridgePort = port;
            }

            RaisePropertyChanged(nameof(BrowserBridgeStatus));
            RaisePropertyChanged(nameof(HasBrowserBridgeError));
        }
    }
}