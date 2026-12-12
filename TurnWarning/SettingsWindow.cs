using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;
using Microsoft.Win32;
using Log = Hearthstone_Deck_Tracker.Utility.Logging.Log;

namespace TurnWarning
{
	internal sealed class SettingsWindow : Window
	{
		private readonly Action<PluginSettings> _save;
		private readonly Action<PluginSettings> _preview;
		private readonly Version _installedVersion;
		private readonly string _baseVersionText;
		private readonly CheckBox _showWindow = new CheckBox { Content = "Show notification window" };
		private readonly CheckBox _playSound = new CheckBox { Content = "Play sound" };
		private readonly CheckBox _notifyMatchFound = new CheckBox { Content = "Notify when a Battlegrounds match is found" };
		private readonly CheckBox _notifyCombatStarted = new CheckBox { Content = "Notify when Combat starts" };
		private readonly CheckBox _showCombatResult = new CheckBox { Content = "Include the previous combat result when available" };
		private readonly TextBox _soundPath = new TextBox();
		private readonly TextBox _title = new TextBox();
		private readonly TextBox _message = new TextBox();
		private readonly TextBox _displaySeconds = new TextBox();
		private readonly TextBox _delayMs = new TextBox();
		private readonly TextBox _pulseIntervalMs = new TextBox();
		private readonly ComboBox _flashMode = NewCombo();
		private readonly ComboBox _pulseMode = NewCombo();
		private readonly ComboBox _monitor = NewCombo();
		private readonly ComboBox _position = NewCombo();
		private readonly ComboBox _style = NewCombo();
		private readonly ComboBox _combatResultStyle = NewCombo();
		private readonly TextBlock _status = new TextBlock
		{
			VerticalAlignment = VerticalAlignment.Center,
			Foreground = new SolidColorBrush(Color.FromRgb(41, 128, 72)),
			TextWrapping = TextWrapping.Wrap,
			Visibility = Visibility.Collapsed
		};
		private readonly List<MonitorChoice> _monitorChoices = new List<MonitorChoice>();
		private readonly TextBlock _versionText = new TextBlock
		{
			TextWrapping = TextWrapping.Wrap,
			VerticalAlignment = VerticalAlignment.Center,
			Foreground = Brushes.DimGray
		};
		private readonly Button _checkUpdatesButton = new Button
		{
			Content = "↻",
			Width = 22,
			Height = 20,
			Margin = new Thickness(0, 0, 6, 0),
			Padding = new Thickness(0),
			ToolTip = "Check for updates"
		};
		private CancellationTokenSource? _updateCheckCancellation;
		private Button? _testButton;
		private Button? _okButton;
		private Button? _applyButton;
		private bool _soundOperationInProgress;
		private bool _closed;

		public SettingsWindow(
			PluginSettings settings,
			Action<PluginSettings> save,
			Action<PluginSettings> preview,
			Version installedVersion)
		{
			_save = save;
			_preview = preview;
			_installedVersion = installedVersion;
			_baseVersionText = "Version " + VersionChecker.ToDisplayVersion(installedVersion);
			_versionText.Text = _baseVersionText;
			_checkUpdatesButton.Click += (_, _) => CheckForUpdates();
			Title = "Turn Warning Settings";
			Width = 760;
			MinWidth = 580;
			MinHeight = 520;
			MaxHeight = Math.Max(MinHeight, SystemParameters.WorkArea.Height - 40);
			Height = Math.Max(MinHeight, Math.Min(860, SystemParameters.WorkArea.Height - 70));
			WindowStartupLocation = WindowStartupLocation.CenterOwner;
			ResizeMode = ResizeMode.CanResize;
			Content = BuildContent();
			LoadSettings(settings);
			Closed += (_, _) =>
			{
				_closed = true;
				_updateCheckCancellation?.Cancel();
				NotificationServices.ClearPreviewSound();
			};
		}

		private UIElement BuildContent()
		{
			var root = new Grid();
			root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
			root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

			var content = new StackPanel { Margin = new Thickness(18, 14, 18, 8) };
			content.Children.Add(BuildEventsGroup());
			content.Children.Add(BuildDeliveryGroup());
			content.Children.Add(BuildPlacementGroup());
			content.Children.Add(BuildTextGroup());
			content.Children.Add(BuildTimingGroup());
			content.Children.Add(BuildResetSection());
			var scroll = new ScrollViewer
			{
				VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
				HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
				Content = content
			};
			Grid.SetRow(scroll, 0);
			root.Children.Add(scroll);

			var footer = BuildFooter();
			Grid.SetRow(footer, 1);
			root.Children.Add(footer);
			return root;
		}

		private UIElement BuildFooter()
		{
			var grid = new Grid { Margin = new Thickness(18, 10, 18, 12) };
			grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
			grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
			grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
			grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

			var versionPanel = new Grid
			{
				VerticalAlignment = VerticalAlignment.Center,
				Margin = new Thickness(0, 0, 8, 0)
			};
			versionPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			versionPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
			versionPanel.Children.Add(_checkUpdatesButton);
			var messages = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
			messages.Children.Add(_versionText);
			messages.Children.Add(_status);
			Grid.SetColumn(messages, 1);
			versionPanel.Children.Add(messages);
			grid.Children.Add(versionPanel);

			var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
			var test = NewButton("TEST NOTIFICATION", 145);
			test.FontWeight = FontWeights.SemiBold;
			test.Background = new SolidColorBrush(Color.FromRgb(224, 218, 199));
			test.Foreground = new SolidColorBrush(Color.FromRgb(62, 58, 49));
			test.BorderBrush = new SolidColorBrush(Color.FromRgb(170, 158, 125));
			test.ToolTip = "Preview the currently displayed settings without saving them";
			test.Click += (_, _) => Preview();
			_testButton = test;

			var ok = NewButton("OK", 60);
			ok.Click += (_, _) => Apply(closeAfterSave: true);
			_okButton = ok;
			var cancel = NewButton("Cancel", 72);
			cancel.Margin = new Thickness(8, 0, 0, 0);
			cancel.Click += (_, _) => Close();
			var apply = NewButton("Apply", 72);
			apply.Margin = new Thickness(8, 0, 0, 0);
			apply.Click += (_, _) => Apply(closeAfterSave: false);
			_applyButton = apply;

			buttons.Children.Add(test);
			buttons.Children.Add(BuildDonateButton());
			buttons.Children.Add(ok);
			buttons.Children.Add(cancel);
			buttons.Children.Add(apply);
			Grid.SetColumn(buttons, 1);
			grid.Children.Add(buttons);
			grid.SizeChanged += (_, e) =>
			{
				if(!e.WidthChanged)
					return;
				var compact = e.NewSize.Width < 660;
				Grid.SetColumnSpan(versionPanel, compact ? 2 : 1);
				Grid.SetRow(buttons, compact ? 1 : 0);
				Grid.SetColumn(buttons, compact ? 0 : 1);
				Grid.SetColumnSpan(buttons, compact ? 2 : 1);
				buttons.Margin = new Thickness(0, compact ? 6 : 0, 0, 0);
			};

			return new Border
			{
				BorderBrush = new SolidColorBrush(Color.FromRgb(210, 210, 210)),
				BorderThickness = new Thickness(0, 1, 0, 0),
				Background = new SolidColorBrush(Color.FromRgb(247, 247, 247)),
				Child = grid
			};
		}

		private Button BuildDonateButton()
		{
			var donateLabel = new StackPanel { Orientation = Orientation.Horizontal };
			using(var stream = typeof(SettingsWindow).Assembly.GetManifestResourceStream("Coffee.png"))
			{
				var bitmap = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
				// Clip the original screenshot to the cup and saucer.
				var cup = new Image
				{
					Source = new CroppedBitmap(bitmap, new Int32Rect(20, 13, 28, 26)),
					Width = 28, Height = 26,
					Clip = Geometry.Parse("M7,4 Q7,-2 11,1 Q13,-1 15,1 Q19,-1 21,3 L24,5 C29,6 28,11 25,13 C34,26 -5,30 1,15 L4,12 L4,7 Q4,5 7,4 Z")
				};
				RenderOptions.SetBitmapScalingMode(cup, BitmapScalingMode.HighQuality);
				donateLabel.Children.Add(new Viewbox { Child = cup, Height = 20, Margin = new Thickness(0, 0, 6, 0) });
			}
			donateLabel.Children.Add(new TextBlock { Text = "Donate", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
			var about = new Button
			{
				Content = donateLabel,
				Padding = new Thickness(5, 0, 5, 0),
				VerticalContentAlignment = VerticalAlignment.Center,
				MinWidth = 112,
				Height = 28,
				Margin = new Thickness(10, 0, 16, 0)
			};
			about.Click += (sender, args) => new AboutWindow(this, _installedVersion).ShowDialog();
			return about;
		}

		private void SetStatus(string text)
		{
			_status.Text = text;
			_status.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
		}

		private async void CheckForUpdates()
		{
			if(_closed || !_checkUpdatesButton.IsEnabled)
				return;

			var cancellation = new CancellationTokenSource();
			_updateCheckCancellation = cancellation;
			_checkUpdatesButton.IsEnabled = false;
			SetVersionText(_baseVersionText + " — checking...");
			try
			{
				var repository = Environment.GetEnvironmentVariable("HDT_TURNWARNING_UPDATE_REPOSITORY");
				if(string.IsNullOrWhiteSpace(repository))
					repository = VersionChecker.DefaultRepository;
				var token = Environment.GetEnvironmentVariable("HDT_TURNWARNING_UPDATE_TOKEN");
				var result = await VersionChecker.CheckAsync(repository, token, _installedVersion, cancellation.Token);
				if(_closed || cancellation.IsCancellationRequested)
					return;
				if(result.UpdateAvailable)
					ShowAvailableUpdate(result.LatestDisplayVersion, repository);
				else
					SetVersionText(_baseVersionText + " — latest");
			}
			catch(OperationCanceledException) when(_closed || cancellation.IsCancellationRequested)
			{
			}
			catch(Exception ex)
			{
				if(!_closed)
				{
					SetVersionText(_baseVersionText + " — check failed");
					Log.Warn(
						"TurnWarning: update check failed (" + ex.GetType().Name + ").",
						"TurnWarning",
						string.Empty);
				}
			}
			finally
			{
				if(ReferenceEquals(_updateCheckCancellation, cancellation))
					_updateCheckCancellation = null;
				if(!_closed)
					_checkUpdatesButton.IsEnabled = true;
				cancellation.Dispose();
			}
		}

		private void SetVersionText(string text)
		{
			_versionText.Inlines.Clear();
			_versionText.Text = text;
			_versionText.ToolTip = null;
		}

		private void ShowAvailableUpdate(string latestVersion, string repository)
		{
			_versionText.Inlines.Clear();
			_versionText.Inlines.Add(new Run(_baseVersionText + " — "));
			var link = new Hyperlink(new Run("update " + latestVersion + " available"))
			{
				ToolTip = "Open the latest release download page"
			};
			link.Click += (_, _) => OpenPage("https://github.com/" + repository + "/releases/latest");
			_versionText.Inlines.Add(link);
			_versionText.ToolTip = "Click the update link to open the latest release download page.";
		}

		internal static void OpenPage(string url)
		{
			try
			{
				Process.Start(new ProcessStartInfo
				{
					FileName = url,
					UseShellExecute = true
				});
			}
			catch(Exception ex)
			{
				Log.Warn(
					"TurnWarning: page could not be opened (" + ex.GetType().Name + ").",
					"TurnWarning",
					string.Empty);
			}
		}

		private GroupBox BuildEventsGroup()
		{
			_combatResultStyle.ItemsSource = new[]
			{
				new Choice<CombatResultStyle>("Full colored line", CombatResultStyle.FullColoredLine),
				new Choice<CombatResultStyle>("Status label", CombatResultStyle.StatusLabel),
				new Choice<CombatResultStyle>("Colored marker", CombatResultStyle.ColoredMarker),
				new Choice<CombatResultStyle>("Result panel", CombatResultStyle.ResultPanel),
				new Choice<CombatResultStyle>("Two-column result", CombatResultStyle.TwoColumn)
			};
			var panel = NewGroupPanel();
			panel.Children.Add(_notifyMatchFound);
			panel.Children.Add(_notifyCombatStarted);
			panel.Children.Add(_showCombatResult);
			panel.Children.Add(Labeled("Combat result appearance", _combatResultStyle));
			return Group("Events", panel);
		}

		private GroupBox BuildDeliveryGroup()
		{
			_pulseMode.ItemsSource = new[]
			{
				new Choice<NotificationPulseMode>("No effect", NotificationPulseMode.None),
				new Choice<NotificationPulseMode>("Pulse 3 times", NotificationPulseMode.Brief),
				new Choice<NotificationPulseMode>("Pulse until Hearthstone is focused", NotificationPulseMode.UntilFocused)
			};
			_flashMode.ItemsSource = new[]
			{
				new Choice<TaskbarFlashMode>("Do not flash", TaskbarFlashMode.None),
				new Choice<TaskbarFlashMode>("Flash 3 times", TaskbarFlashMode.Brief),
				new Choice<TaskbarFlashMode>("Flash until Hearthstone is focused", TaskbarFlashMode.UntilFocused)
			};
			var panel = NewGroupPanel();
			panel.Children.Add(_showWindow);
			panel.Children.Add(_playSound);
			panel.Children.Add(Labeled("Notification window effect", _pulseMode));
			var flashSetting = Labeled("Hearthstone taskbar button", _flashMode);
			flashSetting.ToolTip = "Taskbar flashing never activates the game.";
			panel.Children.Add(flashSetting);

			var browse = NewButton("Browse...", 90);
			browse.Margin = new Thickness(8, 0, 0, 0);
			browse.Click += (_, _) => BrowseSound();
			var soundRow = new DockPanel();
			DockPanel.SetDock(browse, Dock.Right);
			soundRow.Children.Add(browse);
			soundRow.Children.Add(_soundPath);
			panel.Children.Add(Labeled(
				"Custom WAV file",
				soundRow,
				"Use a standard PCM WAV file (not Extensible), up to 5 MB and 10 seconds. Leave the path empty to use the Windows system sound. If a custom sound is unavailable or still loading, the Windows system sound is used instead."));
			return Group("Notification methods", panel);
		}

		private GroupBox BuildPlacementGroup()
		{
			_monitorChoices.Add(new MonitorChoice("Monitor containing the active window", NotificationMonitorMode.ActiveWindow, string.Empty));
			_monitorChoices.Add(new MonitorChoice("Monitor containing Hearthstone", NotificationMonitorMode.Hearthstone, string.Empty));
			_monitorChoices.Add(new MonitorChoice("Primary monitor", NotificationMonitorMode.Primary, string.Empty));
			var index = 1;
			foreach(var screen in Forms.Screen.AllScreens)
			{
				var suffix = screen.Primary ? " (primary)" : string.Empty;
				_monitorChoices.Add(new MonitorChoice($"Monitor {index}: {screen.DeviceName}{suffix}", NotificationMonitorMode.Specific, screen.DeviceName));
				index++;
			}
			_monitor.ItemsSource = _monitorChoices;

			_position.ItemsSource = new[]
			{
				new Choice<NotificationPosition>("Top left", NotificationPosition.TopLeft),
				new Choice<NotificationPosition>("Top right", NotificationPosition.TopRight),
				new Choice<NotificationPosition>("Bottom left", NotificationPosition.BottomLeft),
				new Choice<NotificationPosition>("Bottom right", NotificationPosition.BottomRight),
				new Choice<NotificationPosition>("Center", NotificationPosition.Center)
			};
			_style.ItemsSource = new[]
			{
				new Choice<NotificationStyle>("Standard", NotificationStyle.Banner),
				new Choice<NotificationStyle>("Compact", NotificationStyle.Compact)
			};

			var panel = NewGroupPanel();
			panel.Children.Add(Labeled("Show on", _monitor));
			panel.Children.Add(Labeled("Position", _position));
			panel.Children.Add(Labeled("Size", _style));
			return Group("Screen and position", panel);
		}

		private GroupBox BuildTextGroup()
		{
			var panel = NewGroupPanel();
			panel.Children.Add(Labeled("Title", _title));
			panel.Children.Add(Labeled("Message", _message));
			return Group("Notification text", panel);
		}

		private GroupBox BuildTimingGroup()
		{
			var panel = NewGroupPanel();
			panel.Children.Add(Labeled("Display time, seconds (2-60)", _displaySeconds));
			panel.Children.Add(Labeled("Pulse interval, ms (300-2000)", _pulseIntervalMs));
			panel.Children.Add(Labeled("Focus validation delay, ms (0-3000)", _delayMs));
			return Group("Timing", panel);
		}

		private UIElement BuildResetSection()
		{
			var reset = NewButton("Reset to defaults", 140);
			reset.HorizontalAlignment = HorizontalAlignment.Left;
			reset.ToolTip = "Load default values without saving them";
			reset.Click += (_, _) => ResetToDefaults();
			return new Border
			{
				Margin = new Thickness(2, 2, 0, 8),
				Child = reset
			};
		}

		private void LoadSettings(PluginSettings settings)
		{
			_showWindow.IsChecked = settings.ShowWindow;
			_playSound.IsChecked = settings.PlaySound;
			_notifyMatchFound.IsChecked = settings.NotifyMatchFound;
			_notifyCombatStarted.IsChecked = settings.NotifyCombatStarted;
			_showCombatResult.IsChecked = settings.ShowCombatResult;
			Select(_combatResultStyle, settings.CombatResultStyle);
			_soundPath.Text = settings.SoundPath;
			_title.Text = settings.Title;
			_message.Text = settings.Message;
			_displaySeconds.Text = settings.DisplaySeconds.ToString();
			_pulseIntervalMs.Text = settings.PulseIntervalMs.ToString();
			_delayMs.Text = settings.StabilizationDelayMs.ToString();
			Select(_flashMode, settings.FlashMode);
			Select(_pulseMode, settings.PulseMode);
			Select(_position, settings.Position);
			Select(_style, settings.Style);
			var selectedMonitor = _monitorChoices.FirstOrDefault(x =>
				x.Mode == settings.MonitorMode
				&& (x.Mode != NotificationMonitorMode.Specific || string.Equals(x.DeviceName, settings.MonitorDeviceName, StringComparison.OrdinalIgnoreCase)));
			if(selectedMonitor == null
				&& settings.MonitorMode == NotificationMonitorMode.Specific
				&& !string.IsNullOrWhiteSpace(settings.MonitorDeviceName))
			{
				selectedMonitor = new MonitorChoice(
					$"Monitor: {settings.MonitorDeviceName} (disconnected)",
					NotificationMonitorMode.Specific,
					settings.MonitorDeviceName);
				_monitorChoices.Add(selectedMonitor);
				_monitor.Items.Refresh();
			}
			_monitor.SelectedItem = selectedMonitor ?? _monitorChoices[0];
		}

		private void ResetToDefaults()
		{
			LoadSettings(new PluginSettings());
			SetStatus("Defaults loaded. Click Apply or OK to save.");
		}

		private void BrowseSound()
		{
			var dialog = new OpenFileDialog
			{
				Title = "Select a WAV file",
				Filter = "Wave audio (*.wav)|*.wav|All files (*.*)|*.*",
				CheckFileExists = true
			};
			if(dialog.ShowDialog(this) == true)
				_soundPath.Text = dialog.FileName;
		}

		private async void Preview()
		{
			if(_soundOperationInProgress)
				return;
			SetSoundOperationState(true);
			try
			{
				SetStatus(string.Empty);
				if(!TryReadSettings(out var settings))
					return;
				if(!await ValidateSoundAsync(settings))
					return;
				var prepared = await NotificationServices.PreparePreviewSoundAsync(settings, forceReload: true);
				if(_closed)
					return;
				if(settings.PlaySound && !string.IsNullOrWhiteSpace(settings.SoundPath) && !prepared)
				{
					ValidationError("The selected WAV file could not be loaded for playback.");
					return;
				}
				_preview(settings);
			}
			catch(Exception ex)
			{
				if(!_closed)
					MessageBox.Show(this, "Could not test the notification: " + ex.Message, "Turn Warning", MessageBoxButton.OK, MessageBoxImage.Error);
				else
					Log.Warn("TurnWarning: preview failed after settings closed (" + ex.GetType().Name + ").", "TurnWarning", string.Empty);
			}
			finally
			{
				SetSoundOperationState(false);
			}
		}

		private async void Apply(bool closeAfterSave)
		{
			if(_soundOperationInProgress)
				return;
			SetSoundOperationState(true);
			try
			{
				if(!TryReadSettings(out var settings))
					return;
				if(!await ValidateSoundAsync(settings))
					return;
				if(_closed)
					return;
				_save(settings);
				if(closeAfterSave)
					Close();
				else
					SetStatus("Settings applied.");
			}
			catch(Exception ex)
			{
				if(!_closed)
					MessageBox.Show(this, "Could not save settings: " + ex.Message, "Turn Warning", MessageBoxButton.OK, MessageBoxImage.Error);
				else
					Log.Warn("TurnWarning: save failed after settings closed (" + ex.GetType().Name + ").", "TurnWarning", string.Empty);
			}
			finally
			{
				SetSoundOperationState(false);
			}
		}

		private void SetSoundOperationState(bool inProgress)
		{
			_soundOperationInProgress = inProgress;
			var enabled = !inProgress;
			if(_testButton != null)
				_testButton.IsEnabled = enabled;
			if(_okButton != null)
				_okButton.IsEnabled = enabled;
			if(_applyButton != null)
				_applyButton.IsEnabled = enabled;
		}

		private bool TryReadSettings(out PluginSettings settings)
		{
			settings = new PluginSettings();
			if(!int.TryParse(_displaySeconds.Text, out var seconds) || seconds < 2 || seconds > 60)
				return ValidationError("Display time must be between 2 and 60 seconds.");
			if(!int.TryParse(_delayMs.Text, out var delay) || delay < 0 || delay > 3000)
				return ValidationError("Focus validation delay must be between 0 and 3000 ms.");
			if(!int.TryParse(_pulseIntervalMs.Text, out var pulseInterval) || pulseInterval < 300 || pulseInterval > 2000)
				return ValidationError("Pulse interval must be between 300 and 2000 ms.");
			var soundPath = _soundPath.Text.Trim();
			var monitor = _monitor.SelectedItem as MonitorChoice ?? _monitorChoices[0];
			settings = new PluginSettings
			{
				ShowWindow = _showWindow.IsChecked == true,
				PlaySound = _playSound.IsChecked == true,
				NotifyMatchFound = _notifyMatchFound.IsChecked == true,
				NotifyCombatStarted = _notifyCombatStarted.IsChecked == true,
				ShowCombatResult = _showCombatResult.IsChecked == true,
				CombatResultStyle = Selected<CombatResultStyle>(_combatResultStyle),
				SoundPath = soundPath,
				FlashMode = Selected<TaskbarFlashMode>(_flashMode),
				PulseMode = Selected<NotificationPulseMode>(_pulseMode),
				PulseIntervalMs = pulseInterval,
				MonitorMode = monitor.Mode,
				MonitorDeviceName = monitor.DeviceName,
				Position = Selected<NotificationPosition>(_position),
				Style = Selected<NotificationStyle>(_style),
				Title = _title.Text,
				Message = _message.Text,
				DisplaySeconds = seconds,
				StabilizationDelayMs = delay
			};
			settings.Normalize();
			return true;
		}

		private async Task<bool> ValidateSoundAsync(PluginSettings settings)
		{
			if(!settings.PlaySound || string.IsNullOrWhiteSpace(settings.SoundPath))
				return true;
			SetStatus("Checking sound...");
			var error = await Task.Run(() => ValidateSoundFile(settings.SoundPath));
			if(_closed)
				return false;
			SetStatus(string.Empty);
			return error == null || ValidationError(error);
		}

		private static string? ValidateSoundFile(string path)
		{
			try
			{
				if(!string.Equals(Path.GetExtension(path), ".wav", StringComparison.OrdinalIgnoreCase))
					return "Select a WAV file, or leave the path empty to use the Windows system sound.";
				return WavFileValidator.TryValidate(path, out var error) ? null : error;
			}
			catch(Exception ex) when(ex is ArgumentException || ex is NotSupportedException || ex is System.Security.SecurityException)
			{
				return "The WAV file path is not valid.";
			}
		}

		private bool ValidationError(string message)
		{
			SetStatus(string.Empty);
			MessageBox.Show(this, message, "Turn Warning", MessageBoxButton.OK, MessageBoxImage.Warning);
			return false;
		}

		private static ComboBox NewCombo() => new ComboBox { MinWidth = 250, DisplayMemberPath = "Label" };
		private static Button NewButton(string text, double width) => new Button { Content = text, Width = width, Height = 30 };
		private static StackPanel NewGroupPanel() => new StackPanel { Margin = new Thickness(10, 6, 10, 8) };
		private static GroupBox Group(string title, UIElement content) => new GroupBox { Header = title, Content = content, Margin = new Thickness(0, 0, 0, 8) };

		private static FrameworkElement Labeled(string label, UIElement control, string? helpText = null)
		{
			var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
			grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
			grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
			var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
			Grid.SetColumn(control, 1);
			if(string.IsNullOrEmpty(helpText))
			{
				grid.Children.Add(text);
			}
			else
			{
				text.Margin = new Thickness(0);
				var help = new Button
				{
					Content = "?",
					Width = 20,
					Height = 20,
					Margin = new Thickness(6, 0, 12, 0),
					Padding = new Thickness(0),
					Focusable = false,
					FontWeight = FontWeights.SemiBold,
					Foreground = Brushes.DimGray,
					VerticalAlignment = VerticalAlignment.Center,
					ToolTip = new ToolTip
					{
						Content = new TextBlock
						{
							Text = helpText,
							MaxWidth = 420,
							TextWrapping = TextWrapping.Wrap
						}
					}
				};
				ToolTipService.SetInitialShowDelay(help, 150);
				ToolTipService.SetShowDuration(help, 20000);
				var labelPanel = new StackPanel { Orientation = Orientation.Horizontal };
				labelPanel.Children.Add(text);
				labelPanel.Children.Add(help);
				grid.Children.Add(labelPanel);
			}
			grid.Children.Add(control);
			return grid;
		}

		private static void Select<T>(ComboBox combo, T value) where T : struct
		{
			var items = combo.Items.Cast<object>().OfType<Choice<T>>().ToList();
			combo.SelectedItem = items.FirstOrDefault(x => EqualityComparer<T>.Default.Equals(x.Value, value))
				?? items.FirstOrDefault();
		}

		private static T Selected<T>(ComboBox combo) where T : struct
			=> ((Choice<T>)combo.SelectedItem).Value;

		private sealed class Choice<T> where T : struct
		{
			public Choice(string label, T value) { Label = label; Value = value; }
			public string Label { get; }
			public T Value { get; }
		}

		private sealed class MonitorChoice
		{
			public MonitorChoice(string label, NotificationMonitorMode mode, string deviceName)
			{
				Label = label;
				Mode = mode;
				DeviceName = deviceName;
			}
			public string Label { get; }
			public NotificationMonitorMode Mode { get; }
			public string DeviceName { get; }
		}
	}
}
