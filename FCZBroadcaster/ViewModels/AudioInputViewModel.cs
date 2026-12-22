using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FCZBroadcaster.Models;
using FCZBroadcaster.Services.AudioService;

namespace FCZBroadcaster.ViewModels
{
    public partial class AudioInputViewModel : ObservableObject
    {
        private readonly IAudioCaptureService _audioCaptureService;

        [ObservableProperty]
        private ObservableCollection<AudioInput> _audioInputs;

        [ObservableProperty]
        private AudioInput? _selectedInput;

        [ObservableProperty]
        private float _inputVolume = 1.0f;

        [ObservableProperty]
        private bool _isMuted;

        public AudioInputViewModel(IAudioCaptureService audioCaptureService)
        {
            _audioCaptureService = audioCaptureService;
            _audioInputs = new ObservableCollection<AudioInput>();
            
            LoadAvailableInputs();
        }

        [RelayCommand]
        private void SelectInput(AudioInput input)
        {
            SelectedInput = input;
            _audioCaptureService.StartCapture(input);
        }

        [RelayCommand]
        private void ToggleMute()
        {
            IsMuted = !IsMuted;
            _audioCaptureService.SetMute(IsMuted);
        }

        partial void OnInputVolumeChanged(float value)
        {
            _audioCaptureService.SetInputVolume(value);
        }

        public void RefreshAvailableInputs()
        {
            AudioInputs.Clear();
            LoadAvailableInputs();
        }

        private void LoadAvailableInputs()
        {
            var devices = _audioCaptureService.GetAvailableInputDevices();
            int index = 0;
            
            foreach (var device in devices)
            {
                AudioInputs.Add(new AudioInput
                {
                    Name = device.ProductName,
                    InputType = AudioInputType.Microphone,
                    DeviceIndex = device.DeviceIndex >= 0 ? device.DeviceIndex : index,
                    DeviceId = device.DeviceId
                });
                index++;
            }
        }
    }
}

