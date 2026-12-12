using System;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using Hearthstone_Deck_Tracker.API;
using Hearthstone_Deck_Tracker.Enums;
using Hearthstone_Deck_Tracker.Plugins;
using HdtCore = Hearthstone_Deck_Tracker.API.Core;
using Log = Hearthstone_Deck_Tracker.Utility.Logging.Log;

namespace TurnWarning
{
	public sealed class TurnWarningPlugin : IPlugin
	{
		private static readonly long MatchFoundPollIntervalTicks = Stopwatch.Frequency / 4;
		private static readonly long EntityRaceLogIntervalTicks = Stopwatch.Frequency * 30;
		private readonly TurnBoundaryTracker _tracker = new TurnBoundaryTracker();
		private readonly CombatResultTracker _combatResult = new CombatResultTracker();
		private readonly MatchFoundRequestState _matchFound = new MatchFoundRequestState();
		private readonly object _phaseSyncGate = new object();
		private readonly object _settingsGate = new object();
		private volatile bool _enabled;
		private int _initialRecruitHandled;
		private int _spectatorSuppressionActive;
		private long _nextMatchFoundPollTimestamp;
		private long _lastEntityRaceLogTimestamp;
		private PluginSettings _settings = new PluginSettings();
		private TurnNotificationCoordinator? _notifications;
		private SettingsWindow? _settingsWindow;
		private MenuItem? _menuItem;

		public string Name => "Turn Warning";
		public string Description => "Warns when a Battlegrounds match or Recruit phase starts while Hearthstone is not focused.\n"
			+ "GitHub: https://github.com/" + VersionChecker.DefaultRepository;
		public string ButtonText => "Settings";
		public string Author => "numbereleven-a";
		public Version Version { get; } = new Version(
			VersionChecker.ToDisplayVersion(typeof(TurnWarningPlugin).Assembly.GetName().Version));
		public MenuItem MenuItem
		{
			get
			{
				if(_menuItem != null)
					return _menuItem;
				_menuItem = new MenuItem { Header = "Turn Warning" };
				_menuItem.Click += (_, _) => OpenSettings();
				return _menuItem;
			}
		}

		public void OnLoad()
		{
			lock(_settingsGate)
				_settings = SettingsStore.Load();
			NotificationServices.PrepareSound(GetSettingsSnapshot());
			var dispatcher = Application.Current?.Dispatcher;
			if(dispatcher != null)
				_notifications = new TurnNotificationCoordinator(dispatcher, GetSettingsSnapshot);

			var game = HdtCore.Game;
			lock(_phaseSyncGate)
			{
				_tracker.Initialize(
					matchActive: game != null && !game.IsInMenu,
					isBattlegrounds: game?.IsBattlegroundsMatch == true,
					isCombat: game?.IsBattlegroundsCombatPhase == true,
					isReconnect: game?.CurrentGameStats?.IsReconnect == true);
				_combatResult.Reset();
			}
			_matchFound.End();
			Volatile.Write(ref _initialRecruitHandled, game != null && !game.IsInMenu ? 1 : 0);
			Volatile.Write(ref _spectatorSuppressionActive, 0);
			Interlocked.Exchange(ref _nextMatchFoundPollTimestamp, 0);
			Interlocked.Exchange(ref _lastEntityRaceLogTimestamp, 0);

			_enabled = true;
			GameEventBridge.Attach(this);
		}

		public void OnUnload()
		{
			_enabled = false;
			GameEventBridge.Detach(this);
			lock(_phaseSyncGate)
			{
				_tracker.OnGameEnded();
				_combatResult.Reset();
			}
			_matchFound.End();
			NotificationServices.StopHearthstoneFlash();
			NotificationServices.ClearPreparedSound();
			var notifications = Interlocked.Exchange(ref _notifications, null);
			notifications?.Dispose();
			var settingsWindow = _settingsWindow;
			try
			{
				if(settingsWindow != null && !settingsWindow.Dispatcher.HasShutdownStarted)
					settingsWindow.Dispatcher.BeginInvoke(new Action(() =>
					{
						try
						{
							settingsWindow.Close();
						}
						catch(Exception ex)
						{
							Log.Error(
								"TurnWarning: settings window close failed (" + ex.GetType().Name + ").",
								"TurnWarning",
								string.Empty);
						}
					}));
			}
			catch(InvalidOperationException)
			{
			}
			_settingsWindow = null;
		}

		public void OnButtonPress()
		{
			OpenSettings();
		}

		private void OpenSettings()
		{
			if(!_enabled)
				return;
			var dispatcher = Application.Current?.Dispatcher;
			if(dispatcher == null || dispatcher.HasShutdownStarted)
				return;
			try
			{
				dispatcher.BeginInvoke(new Action(() =>
				{
					try
					{
						ShowSettings();
					}
					catch(Exception ex)
					{
						Log.Error(
							"TurnWarning: settings window failed (" + ex.GetType().Name + ").",
							"TurnWarning",
							string.Empty);
					}
				}));
			}
			catch(InvalidOperationException)
			{
			}
		}

		public void OnUpdate()
		{
			if(!_enabled)
				return;
			var game = HdtCore.Game;
			CombatToken? combatToken = null;
			var enteredCombat = false;
			try
			{
				if(game != null && game.CurrentGameMode == GameMode.Spectator)
				{
					if(Interlocked.Exchange(ref _spectatorSuppressionActive, 1) == 0)
					{
						_matchFound.CancelPending();
						_notifications?.CancelAll();
						lock(_phaseSyncGate)
						{
							_combatResult.Reset();
							_tracker.Observe(false, false, false);
						}
					}
					return;
				}
				Volatile.Write(ref _spectatorSuppressionActive, 0);
				if(game != null)
				{
					var now = Stopwatch.GetTimestamp();
					var next = Interlocked.Read(ref _nextMatchFoundPollTimestamp);
					if(now >= next)
					{
						Interlocked.Exchange(ref _nextMatchFoundPollTimestamp, now + MatchFoundPollIntervalTicks);
						TryHandlePendingMatchFound(game);
					}
				}
				lock(_phaseSyncGate)
				{
					enteredCombat = ObservePhaseLocked(game, out combatToken);
				}
			}
			catch(InvalidOperationException)
			{
				LogEntityRaceThrottled();
				return;
			}
			if(enteredCombat)
				HandleEnteredCombat(combatToken);
		}

		internal void HandleGameStart()
		{
			if(!_enabled)
				return;
			var game = HdtCore.Game;
			_notifications?.CancelAll();
			lock(_phaseSyncGate)
			{
				_tracker.OnGameStarted(game?.IsBattlegroundsMatch == true);
				_combatResult.Reset();
			}
			Volatile.Write(ref _initialRecruitHandled, 0);
			Volatile.Write(ref _spectatorSuppressionActive, 0);
			Interlocked.Exchange(ref _nextMatchFoundPollTimestamp, 0);
			var settings = GetSettingsSnapshot();
			var shouldWait = game != null
				&& settings.NotifyMatchFound
				&& game.CurrentGameMode != GameMode.Spectator
				&& HearthstoneWindowState.IsAway(HearthstoneWindowState.GetStatus());
			_matchFound.Start(shouldWait, DateTime.UtcNow.AddMinutes(1));
		}

		internal void HandleGameEnd()
		{
			if(!_enabled)
				return;
			lock(_phaseSyncGate)
			{
				_tracker.OnGameEnded();
				_combatResult.Reset();
			}
			Volatile.Write(ref _initialRecruitHandled, 1);
			Volatile.Write(ref _spectatorSuppressionActive, 0);
			Interlocked.Exchange(ref _nextMatchFoundPollTimestamp, 0);
			_matchFound.End();
			_notifications?.CancelAll();
			NotificationServices.StopHearthstoneFlash();
		}

		internal void HandleTurnStart(ActivePlayer player)
		{
			if(!_enabled)
				return;
			if(player != ActivePlayer.Player)
			{
				_notifications?.CancelAll();
				return;
			}

			var game = HdtCore.Game;
			if(game == null)
				return;
			if(game.CurrentGameMode == GameMode.Spectator)
			{
				_notifications?.CancelAll();
				return;
			}
			var turnNumber = game.GetTurnNumber();
			if(turnNumber <= 1 && game.IsBattlegroundsMatch)
			{
				_matchFound.CancelPending();
				lock(_phaseSyncGate)
				{
					_tracker.OnPlayerTurnStarted(
						turnNumber,
						matchActive: !game.IsInMenu,
						isBattlegrounds: game.IsBattlegroundsMatch,
						isCombat: game.IsBattlegroundsCombatPhase);
				}
				if(Interlocked.Exchange(ref _initialRecruitHandled, 1) == 0)
				{
					_notifications?.CancelAll();
					if(game.CurrentGameStats?.IsReconnect == true
						|| !HearthstoneWindowState.IsAway(HearthstoneWindowState.GetStatus()))
						return;
					var matchGeneration = _matchFound.CurrentGeneration;
					_notifications?.Schedule(
						NotificationContent.ForInitialRecruit(),
						() => ValidateInitialRecruit(matchGeneration));
				}
				return;
			}
			TurnToken? token;
			CombatResultSummary? combatResult = null;
			lock(_phaseSyncGate)
			{
				if(game.IsBattlegroundsCombatPhase)
					ObservePhaseLocked(game, out _);
				token = _tracker.OnPlayerTurnStarted(
					turnNumber,
					matchActive: !game.IsInMenu,
					isBattlegrounds: game.IsBattlegroundsMatch,
					isCombat: game.IsBattlegroundsCombatPhase);
				if(token != null)
					combatResult = _combatResult.Complete();
			}
			if(token == null)
				return;
			_notifications?.CancelAll();
			// Focus loss is checked only at the turn boundary. Minimizing later in the
			// same shopping phase therefore cannot create a warning.
			if(!HearthstoneWindowState.IsAway(HearthstoneWindowState.GetStatus()))
				return;
			var settings = GetSettingsSnapshot();
			var content = NotificationContent.ForTurn(settings, combatResult);
			_notifications?.Schedule(content, () => ValidatePendingTurn(token));
		}

		private void TryHandlePendingMatchFound(Hearthstone_Deck_Tracker.Hearthstone.GameV2 game)
		{
			if(!_matchFound.TryGetPending(out var matchGeneration, out var deadlineUtc))
				return;
			if(DateTime.UtcNow >= deadlineUtc
				|| game.CurrentGameStats?.IsReconnect == true
				|| HearthstoneWindowState.GetStatus() == HearthstoneWindowStatus.Focused)
			{
				_matchFound.CancelIfCurrent(matchGeneration);
				return;
			}
			var mode = game.CurrentGameMode;
			if(mode == GameMode.None)
				return;
			if(game.IsInMenu
				|| mode == GameMode.Spectator
				|| !game.IsBattlegroundsMatch
				|| game.GetTurnNumber() > 1
				|| game.IsBattlegroundsHeroPickingDone)
			{
				_matchFound.CancelIfCurrent(matchGeneration);
				return;
			}
			if(game.PlayerEntity == null)
				return;

			if(!_matchFound.TryComplete(matchGeneration))
				return;
			_notifications?.Schedule(
				NotificationContent.ForMatchFound(),
				() => ValidateMatchFound(matchGeneration));
		}

		private bool ValidateInitialRecruit(int matchGeneration)
		{
			if(!_enabled || !_matchFound.IsCurrent(matchGeneration))
				return false;
			return TryReadGame(() =>
			{
				var game = HdtCore.Game;
				if(game == null || game.PlayerEntity?.IsCurrentPlayer != true)
					return false;
				return MatchFoundPolicy.CanDeliverInitialRecruit(
					isBattlegrounds: game.IsBattlegroundsMatch,
					isInMenu: game.IsInMenu,
					isSpectator: game.CurrentGameMode == GameMode.Spectator,
					isReconnect: game.CurrentGameStats?.IsReconnect == true,
					heroPickingDone: game.IsBattlegroundsHeroPickingDone,
					isCombat: game.IsBattlegroundsCombatPhase,
					turnNumber: game.GetTurnNumber(),
					isAway: HearthstoneWindowState.IsAway(HearthstoneWindowState.GetStatus()));
			});
		}

		internal void HandleEntityWillTakeDamage(PredamageInfo info)
		{
			if(!_enabled || info?.Entity == null || !info.Entity.IsHero)
				return;
			var game = HdtCore.Game;
			if(game == null || !game.IsBattlegroundsMatch || !game.IsBattlegroundsCombatPhase
				|| game.CurrentGameMode == GameMode.Spectator)
				return;
			CombatSide? side = null;
			if(info.Entity.Id == game.Player?.Hero?.Id)
				side = CombatSide.Player;
			else if(info.Entity.Id == game.Opponent?.Hero?.Id)
				side = CombatSide.Opponent;
			if(side == null)
				return;

			CombatToken? combatToken = null;
			var enteredCombat = false;
			lock(_phaseSyncGate)
			{
				enteredCombat = ObservePhaseLocked(game, out combatToken);
				_combatResult.RecordHeroDamage(side.Value, info.Value);
			}
			if(enteredCombat)
				HandleEnteredCombat(combatToken);
		}

		private bool ObservePhaseLocked(Hearthstone_Deck_Tracker.Hearthstone.GameV2? game, out CombatToken? combatToken)
		{
			combatToken = null;
			var isCombat = game?.IsBattlegroundsCombatPhase == true;
			var transition = _tracker.Observe(
				matchActive: game != null && !game.IsInMenu,
				isBattlegrounds: game?.IsBattlegroundsMatch == true,
				isCombat: isCombat);
			if(transition != PhaseTransition.EnteredCombat || game == null)
				return false;
			_combatResult.Begin(TryIsOpponentHeroAlive(game));
			combatToken = _tracker.OnCombatStarted();
			return true;
		}

		private void HandleEnteredCombat(CombatToken? combatToken)
		{
			_notifications?.CancelAll();
			var settings = GetSettingsSnapshot();
			if(combatToken != null
				&& settings.NotifyCombatStarted
				&& HearthstoneWindowState.IsAway(HearthstoneWindowState.GetStatus()))
			{
				_notifications?.Schedule(
					NotificationContent.ForCombat(),
					() => ValidatePendingCombat(combatToken));
			}
		}

		private bool ValidateMatchFound(int matchGeneration)
		{
			if(!_enabled || !_matchFound.IsCurrent(matchGeneration))
				return false;
			return TryReadGame(() =>
			{
				var game = HdtCore.Game;
				if(game == null || game.PlayerEntity == null)
					return false;
				return MatchFoundPolicy.CanDeliver(
					enabled: GetSettingsSnapshot().NotifyMatchFound,
					isBattlegrounds: game.IsBattlegroundsMatch,
					isInMenu: game.IsInMenu,
					isSpectator: game.CurrentGameMode == GameMode.Spectator,
					isReconnect: game.CurrentGameStats?.IsReconnect == true,
					heroPickingDone: game.IsBattlegroundsHeroPickingDone,
					isAway: HearthstoneWindowState.IsAway(HearthstoneWindowState.GetStatus()));
			});
		}

		private bool ValidatePendingTurn(TurnToken token)
		{
			if(!_enabled)
				return false;
			return TryReadGame(() =>
			{
				var game = HdtCore.Game;
				if(game == null || game.CurrentGameMode == GameMode.Spectator
					|| game.PlayerEntity?.IsCurrentPlayer != true)
					return false;
				if(!_tracker.IsCurrent(
					token,
					game.GetTurnNumber(),
					matchActive: !game.IsInMenu,
					isBattlegrounds: game.IsBattlegroundsMatch,
					isCombat: game.IsBattlegroundsCombatPhase))
					return false;
				return HearthstoneWindowState.IsAway(HearthstoneWindowState.GetStatus());
			});
		}

		private bool ValidatePendingCombat(CombatToken token)
		{
			if(!_enabled)
				return false;
			return TryReadGame(() =>
			{
				var game = HdtCore.Game;
				if(game == null)
					return false;
				if(!_tracker.IsCurrentCombat(
					token,
					matchActive: !game.IsInMenu,
					isBattlegrounds: game.IsBattlegroundsMatch,
					isCombat: game.IsBattlegroundsCombatPhase))
					return false;
				return CombatNotificationPolicy.CanDeliver(
					enabled: GetSettingsSnapshot().NotifyCombatStarted,
					matchActive: !game.IsInMenu,
					isBattlegrounds: game.IsBattlegroundsMatch,
					isSpectator: game.CurrentGameMode == GameMode.Spectator,
					isCombat: game.IsBattlegroundsCombatPhase,
					isAway: HearthstoneWindowState.IsAway(HearthstoneWindowState.GetStatus()));
			});
		}

		private bool TryReadGame(Func<bool> predicate)
		{
			for(var attempt = 0; attempt < 2; attempt++)
			{
				try
				{
					return predicate();
				}
				catch(InvalidOperationException) when(attempt == 0)
				{
					Thread.Yield();
				}
				catch(InvalidOperationException)
				{
					LogEntityRaceThrottled();
					return false;
				}
			}
			return false;
		}

		private bool TryIsOpponentHeroAlive(Hearthstone_Deck_Tracker.Hearthstone.GameV2 game)
		{
			return TryReadGame(() =>
			{
				var opponentHero = game.Opponent?.Hero;
				return opponentHero != null && opponentHero.Health > 0;
			});
		}

		private void LogEntityRaceThrottled()
		{
			var now = Stopwatch.GetTimestamp();
			var last = Interlocked.Read(ref _lastEntityRaceLogTimestamp);
			if(last != 0 && now - last < EntityRaceLogIntervalTicks)
				return;
			if(Interlocked.CompareExchange(ref _lastEntityRaceLogTimestamp, now, last) == last)
				Log.Warn("TurnWarning: skipped transient concurrent game-entity update.", "TurnWarning", string.Empty);
		}

		private PluginSettings GetSettingsSnapshot()
		{
			lock(_settingsGate)
				return _settings.Clone();
		}

		private void SaveSettings(PluginSettings settings)
		{
			if(!_enabled)
				return;
			settings.Normalize();
			SettingsStore.Save(settings);
			// A pending request contains the previous delivery and appearance settings.
			_notifications?.CancelPending();
			lock(_settingsGate)
				_settings = settings.Clone();
			if(settings.FlashMode == TaskbarFlashMode.None)
				NotificationServices.StopHearthstoneFlash();
			_notifications?.CloseTestWindow();
			NotificationServices.ClearPreviewSound();
			NotificationServices.PrepareSound(settings, forceReload: true);
		}

		private void ShowSettings()
		{
			if(!_enabled)
				return;
			if(_settingsWindow != null)
			{
				if(_settingsWindow.WindowState == WindowState.Minimized)
					_settingsWindow.WindowState = WindowState.Normal;
				_settingsWindow.Activate();
				return;
			}
			var window = new SettingsWindow(
				GetSettingsSnapshot(),
				SaveSettings,
				settings => _notifications?.ShowTest(settings),
				Version);
			try
			{
				var owner = Application.Current?.MainWindow;
				if(owner != null && owner.IsVisible)
					window.Owner = owner;
			}
			catch
			{
			}
			window.Closed += (_, _) =>
			{
				if(ReferenceEquals(_settingsWindow, window))
					_settingsWindow = null;
				_notifications?.CloseTestWindow();
			};
			_settingsWindow = window;
			window.Show();
		}
	}
}
