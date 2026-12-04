using System;
using System.Diagnostics;
using System.Windows.Threading;
using Log = Hearthstone_Deck_Tracker.Utility.Logging.Log;

namespace TurnWarning
{
	internal sealed class TurnNotificationCoordinator : IDisposable
	{
		private readonly object _stateGate = new object();
		private readonly Dispatcher _dispatcher;
		private readonly Func<PluginSettings> _settingsProvider;
		private int _pendingGeneration;
		private long _eventSequence;
		private long _lastCancelAllSequence;
		private long _lastTestCancelSequence;
		private long _latestTestSequence;
		private bool _disposed;
		private DispatcherTimer? _pendingTimer;
		private TurnWarningWindow? _window;
		private bool _windowIsTest;
		private long _windowSequence;
		private long _lastFlashSequence;
		private bool _lastFlashWasTest;

		public TurnNotificationCoordinator(
			Dispatcher dispatcher,
			Func<PluginSettings> settingsProvider)
		{
			_dispatcher = dispatcher;
			_settingsProvider = settingsProvider;
		}

		public void Schedule(NotificationContent content, Func<bool> validate)
		{
			int pendingGeneration;
			long sequence;
			lock(_stateGate)
			{
				if(_disposed)
					return;
				pendingGeneration = ++_pendingGeneration;
				sequence = ++_eventSequence;
				_lastTestCancelSequence = sequence;
			}
			var settings = _settingsProvider();
			TryBeginInvoke(() =>
			{
				CloseTestWindowOnUi(sequence);
				ScheduleOnUi(content, validate, settings, pendingGeneration, sequence);
			});
		}

		public void CancelPending()
		{
			int pendingGeneration;
			lock(_stateGate)
			{
				if(_disposed)
					return;
				pendingGeneration = ++_pendingGeneration;
			}
			TryBeginInvoke(() =>
			{
				if(IsPendingGenerationCurrent(pendingGeneration))
					CancelPendingOnUi();
			});
		}

		public void CancelAll()
		{
			int pendingGeneration;
			long cancelSequence;
			lock(_stateGate)
			{
				if(_disposed)
					return;
				pendingGeneration = ++_pendingGeneration;
				cancelSequence = ++_eventSequence;
				_lastCancelAllSequence = cancelSequence;
				_lastTestCancelSequence = cancelSequence;
			}
			TryBeginInvoke(() =>
			{
				if(IsPendingGenerationCurrent(pendingGeneration))
					CancelPendingOnUi();
				if(_window != null && _windowSequence < cancelSequence)
					CloseCurrentWindowOnUi();
				if(_lastFlashSequence > 0 && _lastFlashSequence < cancelSequence)
				{
					_lastFlashSequence = 0;
					_lastFlashWasTest = false;
					NotificationServices.StopHearthstoneFlash();
				}
			});
		}

		public void CloseTestWindow()
		{
			long cancelSequence;
			lock(_stateGate)
			{
				cancelSequence = ++_eventSequence;
				_lastTestCancelSequence = cancelSequence;
				if(_disposed)
					return;
			}
			TryBeginInvoke(() => CloseTestWindowOnUi(cancelSequence));
		}

		public void ShowTest(PluginSettings settings)
		{
			long sequence;
			lock(_stateGate)
			{
				if(_disposed)
					return;
				sequence = ++_eventSequence;
				_latestTestSequence = sequence;
			}
			var snapshot = settings.Clone();
			snapshot.Normalize();
			var content = NotificationContent.ForTurn(snapshot,
				snapshot.ShowCombatResult ? new CombatResultSummary(CombatOutcome.Win, 8) : null);
			TryBeginInvoke(() =>
			{
				if(CanDeliverTest(sequence))
					Deliver(snapshot, content, isTest: true, sequence: sequence, pendingGeneration: 0);
			});
		}

		private void ScheduleOnUi(
			NotificationContent content,
			Func<bool> validate,
			PluginSettings settings,
			int pendingGeneration,
			long sequence)
		{
			if(!CanDeliverPending(pendingGeneration, sequence))
				return;
			CancelPendingOnUi();
			var startedTimestamp = Stopwatch.GetTimestamp();
			var delayMs = settings.StabilizationDelayMs;
			var intervalMs = delayMs <= 0 ? 1 : Math.Min(100, delayMs);
			var timer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher)
			{
				Interval = TimeSpan.FromMilliseconds(intervalMs)
			};
			_pendingTimer = timer;
			timer.Tick += (_, _) =>
			{
				if(!CanDeliverPending(pendingGeneration, sequence))
				{
					StopTimerOnUi(timer);
					return;
				}
				if(HearthstoneWindowState.GetStatus() == HearthstoneWindowStatus.Focused)
				{
					StopTimerOnUi(timer);
					return;
				}
				if(delayMs > 0 && ElapsedMilliseconds(startedTimestamp) < delayMs)
					return;
				StopTimerOnUi(timer);
				try
				{
					if(CanDeliverPending(pendingGeneration, sequence) && validate())
						Deliver(settings, content, isTest: false, sequence: sequence, pendingGeneration: pendingGeneration);
				}
				catch(Exception ex)
				{
					Log.Error(
						"TurnWarning: notification delivery failed (" + ex.GetType().Name + ").",
						"TurnWarning",
						string.Empty);
				}
			};
			timer.Start();
		}

		private void Deliver(
			PluginSettings settings,
			NotificationContent content,
			bool isTest,
			long sequence,
			int pendingGeneration)
		{
			if(!CanDeliver(isTest, pendingGeneration, sequence))
				return;
			if(!isTest && !HearthstoneWindowState.IsAway(HearthstoneWindowState.GetStatus()))
				return;
			if(!CanDeliver(isTest, pendingGeneration, sequence))
				return;
			CloseCurrentWindowOnUi();
			if(settings.FlashMode != TaskbarFlashMode.None)
			{
				_lastFlashSequence = sequence;
				_lastFlashWasTest = isTest;
				NotificationServices.FlashHearthstone(settings.FlashMode);
			}
			if(isTest)
				NotificationServices.PlayPreviewSound(settings);
			else
				NotificationServices.PlaySound(settings);
			if(!settings.ShowWindow)
				return;
			var window = new TurnWarningWindow(settings, content, isTest);
			_window = window;
			_windowIsTest = isTest;
			_windowSequence = sequence;
			window.Closed += (_, _) =>
			{
				if(ReferenceEquals(_window, window))
				{
					_window = null;
					_windowIsTest = false;
					_windowSequence = 0;
				}
			};
			window.Show();
		}

		private void CloseTestWindowOnUi(long cancelSequence)
		{
			if(_windowIsTest && _windowSequence < cancelSequence)
				CloseCurrentWindowOnUi();
			if(_lastFlashWasTest && _lastFlashSequence > 0 && _lastFlashSequence < cancelSequence)
			{
				_lastFlashSequence = 0;
				_lastFlashWasTest = false;
				NotificationServices.StopHearthstoneFlash();
			}
		}

		private void StopTimerOnUi(DispatcherTimer timer)
		{
			if(ReferenceEquals(_pendingTimer, timer))
				CancelPendingOnUi();
			else
				timer.Stop();
		}

		private void CancelPendingOnUi()
		{
			_pendingTimer?.Stop();
			_pendingTimer = null;
		}

		private void CloseCurrentWindowOnUi()
		{
			var window = _window;
			_window = null;
			_windowIsTest = false;
			_windowSequence = 0;
			window?.Close();
		}

		public void Dispose()
		{
			lock(_stateGate)
			{
				if(_disposed)
					return;
				_disposed = true;
				_pendingGeneration++;
				var cancelSequence = ++_eventSequence;
				_lastCancelAllSequence = cancelSequence;
				_lastTestCancelSequence = cancelSequence;
			}
			NotificationServices.ClearPreviewSound();
			TryBeginInvoke(() =>
			{
				CancelPendingOnUi();
				CloseCurrentWindowOnUi();
				_lastFlashSequence = 0;
				_lastFlashWasTest = false;
			});
		}

		private bool IsPendingGenerationCurrent(int pendingGeneration)
		{
			lock(_stateGate)
				return !_disposed && pendingGeneration == _pendingGeneration;
		}

		private bool CanDeliver(bool isTest, int pendingGeneration, long sequence)
			=> isTest
				? CanDeliverTest(sequence)
				: CanDeliverPending(pendingGeneration, sequence);

		private bool CanDeliverPending(int pendingGeneration, long sequence)
		{
			lock(_stateGate)
				return !_disposed
					&& pendingGeneration == _pendingGeneration
					&& sequence > _lastCancelAllSequence;
		}

		private bool CanDeliverTest(long sequence)
		{
			lock(_stateGate)
				return !_disposed
					&& sequence == _latestTestSequence
					&& sequence > _lastTestCancelSequence;
		}

		private static double ElapsedMilliseconds(long startedTimestamp)
			=> (Stopwatch.GetTimestamp() - startedTimestamp) * 1000.0 / Stopwatch.Frequency;

		private void TryBeginInvoke(Action action)
		{
			if(_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
				return;
			try
			{
				_dispatcher.BeginInvoke(new Action(() =>
				{
					try
					{
						action();
					}
					catch(Exception ex)
					{
						Log.Error(
							"TurnWarning: UI action failed (" + ex.GetType().Name + ").",
							"TurnWarning",
							string.Empty);
					}
				}));
			}
			catch(InvalidOperationException)
			{
				// HDT may be closing between the shutdown check and BeginInvoke.
			}
		}
	}
}
