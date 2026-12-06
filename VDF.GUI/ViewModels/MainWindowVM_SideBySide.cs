// /*
//     Copyright (C) 2026 0x90d
//     This file is part of VideoDuplicateFinder
//     VideoDuplicateFinder is free software: you can redistribute it and/or modify
//     it under the terms of the GNU Affero General Public License as published by
//     the Free Software Foundation, either version 3 of the License, or
//     (at your option) any later version.
//     VideoDuplicateFinder is distributed in the hope that it will be useful,
//     but WITHOUT ANY WARRANTY without even the implied warranty of
//     MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
//     GNU Affero General Public License for more details.
//     You should have received a copy of the GNU Affero General Public License
//     along with VideoDuplicateFinder.  If not, see <http://www.gnu.org/licenses/>.
// */
//

using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive;
using System.Threading;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using ReactiveUI;
using VDF.Core.FFTools;
using VDF.GUI.Data;

namespace VDF.GUI.ViewModels {
	public partial class MainWindowVM {
		const int SideBySideImageCacheCapacity = 16;

		readonly Dictionary<string, Bitmap> _sideBySideImageCache = new(StringComparer.Ordinal);
		readonly LinkedList<string> _sideBySideImageCacheLru = new();
		readonly object _sideBySideCacheGate = new();

		readonly List<(Guid GroupId, int LeftIndex, int RightIndex, bool TouchedSelectionUndo)> _sideBySideUndoHistory = new();

		List<ResultsItemRow> _sideBySideGroupRows = new();
		CullingPairFlow? _sideBySideFlow;
		Guid? _sideBySideGroupId;
		Guid? _sideBySidePendingGroupId;
		int _sideBySideGroupIndex = -1;
		CancellationTokenSource? _sideBySideLoadCts;
		int _sideBySideLoadVersion;

		public bool IsSideBySideMode {
			get => SettingsFile.Instance.ResultsSideBySideMode;
			set => SettingsFile.Instance.ResultsSideBySideMode = value;
		}

		public bool IsListViewMode => !IsSideBySideMode;

		public bool SideBySideAutoAdvance {
			get => SettingsFile.Instance.ResultsSideBySideAutoAdvance;
			set => SettingsFile.Instance.ResultsSideBySideAutoAdvance = value;
		}

		public bool SideBySideHasGroup {
			get;
			private set => this.RaiseAndSetIfChanged(ref field, value);
		}

		public bool SideBySideHasPair {
			get;
			private set => this.RaiseAndSetIfChanged(ref field, value);
		}

		public DuplicateItemVM? SideBySideLeftItem {
			get;
			private set => this.RaiseAndSetIfChanged(ref field, value);
		}

		public DuplicateItemVM? SideBySideRightItem {
			get;
			private set => this.RaiseAndSetIfChanged(ref field, value);
		}

		public bool SideBySideLeftChecked {
			get => SideBySideLeftItem?.Checked ?? false;
			set {
				if (SideBySideLeftItem != null && SideBySideLeftItem.Checked != value)
					SideBySideLeftItem.Checked = value;
			}
		}

		public bool SideBySideRightChecked {
			get => SideBySideRightItem?.Checked ?? false;
			set {
				if (SideBySideRightItem != null && SideBySideRightItem.Checked != value)
					SideBySideRightItem.Checked = value;
			}
		}

		public Bitmap? SideBySideLeftImage {
			get;
			private set => this.RaiseAndSetIfChanged(ref field, value);
		}

		public Bitmap? SideBySideRightImage {
			get;
			private set => this.RaiseAndSetIfChanged(ref field, value);
		}

		public bool SideBySideIsLoadingImages {
			get;
			private set => this.RaiseAndSetIfChanged(ref field, value);
		}

		public bool SideBySideIsLeftBest {
			get;
			private set => this.RaiseAndSetIfChanged(ref field, value);
		}

		public bool SideBySideIsRightBest {
			get;
			private set => this.RaiseAndSetIfChanged(ref field, value);
		}

		public string SideBySideLeftFileName {
			get;
			private set => this.RaiseAndSetIfChanged(ref field, value);
		} = string.Empty;

		public string SideBySideLeftFolder {
			get;
			private set => this.RaiseAndSetIfChanged(ref field, value);
		} = string.Empty;

		public string SideBySideLeftPath {
			get;
			private set => this.RaiseAndSetIfChanged(ref field, value);
		} = string.Empty;

		public string SideBySideRightFileName {
			get;
			private set => this.RaiseAndSetIfChanged(ref field, value);
		} = string.Empty;

		public string SideBySideRightFolder {
			get;
			private set => this.RaiseAndSetIfChanged(ref field, value);
		} = string.Empty;

		public string SideBySideRightPath {
			get;
			private set => this.RaiseAndSetIfChanged(ref field, value);
		} = string.Empty;

		public string SideBySideGroupCounterText {
			get;
			private set => this.RaiseAndSetIfChanged(ref field, value);
		} = string.Empty;

		public string SideBySidePairInfoText {
			get;
			private set => this.RaiseAndSetIfChanged(ref field, value);
		} = string.Empty;

		public bool SideBySideShowPairInfo => !string.IsNullOrEmpty(SideBySidePairInfoText);

		public string SideBySideMatchText {
			get;
			private set => this.RaiseAndSetIfChanged(ref field, value);
		} = string.Empty;

		public bool SideBySideHasMatchText => !string.IsNullOrEmpty(SideBySideMatchText);

		public double SideBySideProgressPercent {
			get;
			private set => this.RaiseAndSetIfChanged(ref field, value);
		}

		public ObservableCollection<MetaChip> SideBySideLeftChips { get; } = new();
		public ObservableCollection<MetaChip> SideBySideRightChips { get; } = new();

		public string SideBySideFeedbackText {
			get;
			private set {
				this.RaiseAndSetIfChanged(ref field, value);
				this.RaisePropertyChanged(nameof(SideBySideHasFeedback));
			}
		} = string.Empty;

		public bool SideBySideHasFeedback => !string.IsNullOrEmpty(SideBySideFeedbackText);

		public ReactiveCommand<string, Unit> SetResultsViewModeCommand => ReactiveCommand.Create<string>(mode => {
			IsSideBySideMode = string.Equals(mode, "SideBySide", StringComparison.OrdinalIgnoreCase);
		});

		public ReactiveCommand<ResultsGroupHeader, Unit> OpenGroupInSideBySideCommand => ReactiveCommand.Create<ResultsGroupHeader>(header => {
			if (header == null) return;
			_sideBySidePendingGroupId = header.GroupId;
			if (!IsSideBySideMode)
				IsSideBySideMode = true;
			else {
				_sideBySidePendingGroupId = null;
				EnterSideBySideMode(header.GroupId);
			}
		});

		public ReactiveCommand<Unit, Unit> SideBySidePreviousGroupCommand => ReactiveCommand.Create(() => {
			if (resultsGroups.Count == 0) return;
			if (_sideBySideGroupIndex > 0) {
				SideBySideFeedbackText = string.Empty;
				LoadSideBySideGroupAt(_sideBySideGroupIndex - 1);
			}
		});

		public ReactiveCommand<Unit, Unit> SideBySideNextGroupCommand => ReactiveCommand.Create(() => {
			if (resultsGroups.Count == 0) return;
			if (_sideBySideGroupIndex + 1 < resultsGroups.Count) {
				SideBySideFeedbackText = string.Empty;
				LoadSideBySideGroupAt(_sideBySideGroupIndex + 1);
			}
			else {
				SetSideBySideFeedback(App.Lang["Comparer.NoMoreGroups"]);
			}
		});

		public ReactiveCommand<Unit, Unit> SideBySideKeepLeftCommand => ReactiveCommand.Create(() => {
			if (!SideBySideHasGroup || SideBySideLeftItem == null || SideBySideRightItem == null || _sideBySideGroupId == null || _sideBySideFlow == null)
				return;
			int stackBefore = selectionUndoStack.Count;
			using (BeginSelectionUndoBatch()) {
				SideBySideLeftItem.Checked = false;
				if (!SideBySideRightItem.IsTombstone && !SideBySideRightItem.IsOffline)
					SideBySideRightItem.Checked = true;
			}
			RecordSideBySideUndoStep(_sideBySideGroupId.Value, _sideBySideFlow.LeftIndex, _sideBySideFlow.RightIndex, selectionUndoStack.Count > stackBefore);
			SetSideBySideFeedback(App.Lang["Results.SideBySide.FeedbackKeptLeft"]);
			if (SideBySideAutoAdvance)
				AdvanceSideBySideAfterDecision(CullingPairFlow.Decision.KeepLeft);
		});

		public ReactiveCommand<Unit, Unit> SideBySideKeepRightCommand => ReactiveCommand.Create(() => {
			if (!SideBySideHasGroup || SideBySideLeftItem == null || SideBySideRightItem == null || _sideBySideGroupId == null || _sideBySideFlow == null)
				return;
			int stackBefore = selectionUndoStack.Count;
			using (BeginSelectionUndoBatch()) {
				SideBySideRightItem.Checked = false;
				if (!SideBySideLeftItem.IsTombstone && !SideBySideLeftItem.IsOffline)
					SideBySideLeftItem.Checked = true;
			}
			RecordSideBySideUndoStep(_sideBySideGroupId.Value, _sideBySideFlow.LeftIndex, _sideBySideFlow.RightIndex, selectionUndoStack.Count > stackBefore);
			SetSideBySideFeedback(App.Lang["Results.SideBySide.FeedbackKeptRight"]);
			if (SideBySideAutoAdvance)
				AdvanceSideBySideAfterDecision(CullingPairFlow.Decision.KeepRight);
		});

		public ReactiveCommand<Unit, Unit> SideBySideDeleteLeftCommand => ReactiveCommand.Create(() => {
			if (!SideBySideHasGroup || SideBySideLeftItem == null || _sideBySideGroupId == null || _sideBySideFlow == null)
				return;
			int stackBefore = selectionUndoStack.Count;
			using (BeginSelectionUndoBatch()) {
				if (!SideBySideLeftItem.IsTombstone && !SideBySideLeftItem.IsOffline)
					SideBySideLeftItem.Checked = true;
			}
			RecordSideBySideUndoStep(_sideBySideGroupId.Value, _sideBySideFlow.LeftIndex, _sideBySideFlow.RightIndex, selectionUndoStack.Count > stackBefore);
			SetSideBySideFeedback(App.Lang["Results.SideBySide.FeedbackMarkedLeft"]);
			if (SideBySideAutoAdvance)
				AdvanceSideBySideAfterDecision(SideBySideHasPair ? CullingPairFlow.Decision.KeepRight : CullingPairFlow.Decision.Skip);
		});

		public ReactiveCommand<Unit, Unit> SideBySideDeleteRightCommand => ReactiveCommand.Create(() => {
			if (!SideBySideHasGroup || SideBySideRightItem == null || _sideBySideGroupId == null || _sideBySideFlow == null)
				return;
			int stackBefore = selectionUndoStack.Count;
			using (BeginSelectionUndoBatch()) {
				if (!SideBySideRightItem.IsTombstone && !SideBySideRightItem.IsOffline)
					SideBySideRightItem.Checked = true;
			}
			RecordSideBySideUndoStep(_sideBySideGroupId.Value, _sideBySideFlow.LeftIndex, _sideBySideFlow.RightIndex, selectionUndoStack.Count > stackBefore);
			SetSideBySideFeedback(App.Lang["Results.SideBySide.FeedbackMarkedRight"]);
			if (SideBySideAutoAdvance)
				AdvanceSideBySideAfterDecision(CullingPairFlow.Decision.KeepLeft);
		});

		public ReactiveCommand<Unit, Unit> SideBySideKeepBothCommand => ReactiveCommand.Create(() => {
			if (!SideBySideHasGroup || SideBySideLeftItem == null || _sideBySideGroupId == null || _sideBySideFlow == null)
				return;
			int stackBefore = selectionUndoStack.Count;
			using (BeginSelectionUndoBatch()) {
				SideBySideLeftItem.Checked = false;
				if (SideBySideRightItem != null)
					SideBySideRightItem.Checked = false;
			}
			RecordSideBySideUndoStep(_sideBySideGroupId.Value, _sideBySideFlow.LeftIndex, _sideBySideFlow.RightIndex, selectionUndoStack.Count > stackBefore);
			SetSideBySideFeedback(App.Lang["Results.SideBySide.FeedbackKeptBoth"]);
			AdvanceSideBySideAfterDecision(CullingPairFlow.Decision.Skip);
		});

		public ReactiveCommand<Unit, Unit> SideBySideDeleteBothCommand => ReactiveCommand.Create(() => {
			if (!SideBySideHasGroup || SideBySideLeftItem == null || SideBySideRightItem == null || _sideBySideGroupId == null || _sideBySideFlow == null)
				return;
			int stackBefore = selectionUndoStack.Count;
			using (BeginSelectionUndoBatch()) {
				if (!SideBySideLeftItem.IsTombstone && !SideBySideLeftItem.IsOffline)
					SideBySideLeftItem.Checked = true;
				if (!SideBySideRightItem.IsTombstone && !SideBySideRightItem.IsOffline)
					SideBySideRightItem.Checked = true;
			}
			RecordSideBySideUndoStep(_sideBySideGroupId.Value, _sideBySideFlow.LeftIndex, _sideBySideFlow.RightIndex, selectionUndoStack.Count > stackBefore);
			SetSideBySideFeedback(App.Lang["Results.SideBySide.FeedbackDeletedBoth"]);
			if (SideBySideAutoAdvance)
				AdvanceSideBySideAfterDecision(CullingPairFlow.Decision.Skip);
		});

		public ReactiveCommand<Unit, Unit> SideBySideNotAMatchCommand => ReactiveCommand.CreateFromTask(async () => {
			if (_sideBySideGroupId is not Guid gid) return;
			await MarkGroupAsNotAMatch(gid);
		});

		public ReactiveCommand<Unit, Unit> SideBySideUndoCommand => ReactiveCommand.Create(() => {
			if (_sideBySideUndoHistory.Count == 0) {
				UndoSelectionCommand.Execute().Subscribe();
				SideBySideFeedbackText = string.Empty;
				return;
			}
			var step = _sideBySideUndoHistory[^1];
			_sideBySideUndoHistory.RemoveAt(_sideBySideUndoHistory.Count - 1);
			if (step.TouchedSelectionUndo)
				UndoSelectionCommand.Execute().Subscribe();
			SideBySideFeedbackText = string.Empty;
			int idx = resultsGroups.FindIndex(g => g.GroupId == step.GroupId);
			if (idx >= 0)
				LoadSideBySideGroupAt(idx, step.LeftIndex, step.RightIndex);
		});

		public ReactiveCommand<Unit, Unit> SideBySideOpenFullComparerCommand => ReactiveCommand.Create(() => {
			if (_sideBySideGroupId is Guid gid)
				CompareGroup(gid);
		});

		public ReactiveCommand<Unit, Unit> SideBySideOpenLeftFileCommand => ReactiveCommand.Create(() => {
			if (SideBySideLeftItem != null)
				OpenItemCommand.Execute(SideBySideLeftItem).Subscribe();
		});

		public ReactiveCommand<Unit, Unit> SideBySideOpenRightFileCommand => ReactiveCommand.Create(() => {
			if (SideBySideRightItem != null)
				OpenItemCommand.Execute(SideBySideRightItem).Subscribe();
		});

		void OnSideBySideModeSettingChanged() {
			this.RaisePropertyChanged(nameof(IsSideBySideMode));
			this.RaisePropertyChanged(nameof(IsListViewMode));
			if (IsSideBySideMode) {
				Guid? target = _sideBySidePendingGroupId ?? GetSelectedDuplicateItem()?.ItemInfo.GroupId;
				_sideBySidePendingGroupId = null;
				EnterSideBySideMode(target);
			}
			else {
				CancelSideBySideImageLoading();
				if (_sideBySideGroupId is Guid gid) {
					var targetRow = ResultsRows.OfType<ResultsItemRow>().FirstOrDefault(r => r.Item.ItemInfo.GroupId == gid);
					if (targetRow != null)
						NewResultsSelectAndScrollTo?.Invoke(targetRow);
				}
			}
		}

		void EnterSideBySideMode(Guid? preferredGroupId = null) {
			if (resultsGroups.Count == 0) {
				ClearSideBySideState();
				return;
			}
			int idx = preferredGroupId.HasValue
				? resultsGroups.FindIndex(g => g.GroupId == preferredGroupId.Value)
				: -1;
			if (idx < 0)
				idx = Math.Clamp(_sideBySideGroupIndex, 0, resultsGroups.Count - 1);
			SideBySideFeedbackText = string.Empty;
			LoadSideBySideGroupAt(idx);
		}

		internal void SyncSideBySideAfterRebuild() {
			if (!IsSideBySideMode) return;
			if (resultsGroups.Count == 0) {
				ClearSideBySideState();
				return;
			}
			if (_sideBySideGroupId is Guid gid) {
				int idx = resultsGroups.FindIndex(g => g.GroupId == gid);
				if (idx >= 0) {
					int leftIdx = SideBySideLeftItem != null
						? resultsGroups[idx].Rows.ToList().FindIndex(r => ReferenceEquals(r.Item, SideBySideLeftItem))
						: 0;
					int rightIdx = SideBySideRightItem != null
						? resultsGroups[idx].Rows.ToList().FindIndex(r => ReferenceEquals(r.Item, SideBySideRightItem))
						: 1;
					LoadSideBySideGroupAt(idx, leftIdx >= 0 ? leftIdx : 0, rightIdx >= 0 ? rightIdx : 1);
					return;
				}
			}
			int clamped = Math.Clamp(_sideBySideGroupIndex, 0, resultsGroups.Count - 1);
			LoadSideBySideGroupAt(clamped);
		}

		void ClearSideBySideState() {
			CancelSideBySideImageLoading();
			_sideBySideGroupRows = new();
			_sideBySideFlow = null;
			_sideBySideGroupId = null;
			_sideBySideGroupIndex = -1;
			SideBySideHasGroup = false;
			SideBySideHasPair = false;
			SideBySideLeftItem = null;
			SideBySideRightItem = null;
			SideBySideLeftImage = null;
			SideBySideRightImage = null;
			SideBySideIsLeftBest = false;
			SideBySideIsRightBest = false;
			SideBySideLeftFileName = string.Empty;
			SideBySideLeftFolder = string.Empty;
			SideBySideLeftPath = string.Empty;
			SideBySideRightFileName = string.Empty;
			SideBySideRightFolder = string.Empty;
			SideBySideRightPath = string.Empty;
			SideBySideGroupCounterText = string.Empty;
			SideBySidePairInfoText = string.Empty;
			SideBySideMatchText = string.Empty;
			SideBySideProgressPercent = 0;
			SideBySideLeftChips.Clear();
			SideBySideRightChips.Clear();
			this.RaisePropertyChanged(nameof(SideBySideLeftChecked));
			this.RaisePropertyChanged(nameof(SideBySideRightChecked));
			this.RaisePropertyChanged(nameof(SideBySideShowPairInfo));
			this.RaisePropertyChanged(nameof(SideBySideHasMatchText));
		}

		void LoadSideBySideGroupAt(int index, int? restoreLeftIndex = null, int? restoreRightIndex = null) {
			if (index < 0 || index >= resultsGroups.Count) {
				ClearSideBySideState();
				return;
			}
			var header = resultsGroups[index];
			_sideBySideGroupIndex = index;
			_sideBySideGroupId = header.GroupId;
			_sideBySideGroupRows = header.Rows.ToList();
			_sideBySideFlow = new CullingPairFlow(_sideBySideGroupRows.Count);

			if (restoreLeftIndex is int l && restoreRightIndex is int r &&
				l >= 0 && r >= 0 && l < _sideBySideGroupRows.Count && r < _sideBySideGroupRows.Count && l != r) {
				_sideBySideFlow.SetPair(l, r);
			}

			SideBySideHasGroup = true;
			SideBySideGroupCounterText = string.Format(App.Lang["Comparer.GroupInfo"], index + 1, resultsGroups.Count);
			SideBySideProgressPercent = (index + 1) * 100.0 / resultsGroups.Count;
			SideBySideMatchText = header.SimilarityRangeDisplay;
			this.RaisePropertyChanged(nameof(SideBySideHasMatchText));

			ApplyCurrentSideBySidePair();
		}

		void ApplyCurrentSideBySidePair() {
			if (_sideBySideFlow == null || _sideBySideGroupRows.Count == 0) {
				ClearSideBySideState();
				return;
			}

			var leftRow = _sideBySideGroupRows[_sideBySideFlow.LeftIndex];
			ResultsItemRow? rightRow = _sideBySideFlow.RightIndex < _sideBySideGroupRows.Count
				? _sideBySideGroupRows[_sideBySideFlow.RightIndex]
				: null;

			SideBySideLeftItem = leftRow.Item;
			SideBySideRightItem = rightRow?.Item;
			SideBySideHasPair = SideBySideLeftItem != null && SideBySideRightItem != null;
			SideBySideIsLeftBest = leftRow.IsBest;
			SideBySideIsRightBest = rightRow?.IsBest ?? false;

			SideBySideLeftFileName = System.IO.Path.GetFileName(leftRow.Item.ItemInfo.Path);
			SideBySideLeftFolder = System.IO.Path.GetDirectoryName(leftRow.Item.ItemInfo.Path) ?? string.Empty;
			SideBySideLeftPath = leftRow.Item.ItemInfo.Path;

			if (rightRow != null) {
				SideBySideRightFileName = System.IO.Path.GetFileName(rightRow.Item.ItemInfo.Path);
				SideBySideRightFolder = System.IO.Path.GetDirectoryName(rightRow.Item.ItemInfo.Path) ?? string.Empty;
				SideBySideRightPath = rightRow.Item.ItemInfo.Path;
			}
			else {
				SideBySideRightFileName = string.Empty;
				SideBySideRightFolder = string.Empty;
				SideBySideRightPath = string.Empty;
			}

			SideBySidePairInfoText = _sideBySideGroupRows.Count > 2 && _sideBySideFlow.PairCount > 0
				? string.Format(App.Lang["Comparer.PairInfo"], _sideBySideFlow.PairNumber, _sideBySideFlow.PairCount, _sideBySideGroupRows.Count)
				: string.Empty;
			this.RaisePropertyChanged(nameof(SideBySideShowPairInfo));
			this.RaisePropertyChanged(nameof(SideBySideLeftChecked));
			this.RaisePropertyChanged(nameof(SideBySideRightChecked));

			SideBySideLeftChips.Clear();
			SideBySideRightChips.Clear();
			foreach (var chip in ComparerChips.Build(leftRow.Item.ItemInfo, rightRow?.Item.ItemInfo))
				SideBySideLeftChips.Add(chip);
			if (rightRow != null) {
				foreach (var chip in ComparerChips.Build(rightRow.Item.ItemInfo, leftRow.Item.ItemInfo))
					SideBySideRightChips.Add(chip);
			}

			LoadSideBySidePairImages(SideBySideLeftItem, SideBySideRightItem);
		}

		void AdvanceSideBySideAfterDecision(CullingPairFlow.Decision decision) {
			if (_sideBySideFlow == null) return;
			var step = _sideBySideFlow.Advance(decision);
			if (!step.GroupFinished) {
				ApplyCurrentSideBySidePair();
				return;
			}
			if (_sideBySideGroupIndex + 1 < resultsGroups.Count) {
				LoadSideBySideGroupAt(_sideBySideGroupIndex + 1);
				return;
			}
			SetSideBySideFeedback(App.Lang["Comparer.NoMoreGroups"]);
		}

		void RecordSideBySideUndoStep(Guid groupId, int leftIndex, int rightIndex, bool touchedSelectionUndo) {
			_sideBySideUndoHistory.Add((groupId, leftIndex, rightIndex, touchedSelectionUndo));
			if (_sideBySideUndoHistory.Count > MaxSelectionUndoSteps)
				_sideBySideUndoHistory.RemoveAt(0);
		}

		void SetSideBySideFeedback(string text) {
			SideBySideFeedbackText = text;
			if (!string.IsNullOrEmpty(text))
				Announce(text);
		}

		void CancelSideBySideImageLoading() {
			_sideBySideLoadCts?.Cancel();
			_sideBySideLoadCts = null;
			_sideBySideLoadVersion++;
			SideBySideIsLoadingImages = false;
		}

		void LoadSideBySidePairImages(DuplicateItemVM? left, DuplicateItemVM? right) {
			CancelSideBySideImageLoading();
			int version = _sideBySideLoadVersion;

			var cachedLeft = TryGetCachedFullImage(left);
			var cachedRight = TryGetCachedFullImage(right);
			SideBySideLeftImage = cachedLeft ?? left?.Thumbnail;
			SideBySideRightImage = cachedRight ?? right?.Thumbnail;

			bool needLeft = cachedLeft == null && NeedsFullImageLoad(left);
			bool needRight = cachedRight == null && NeedsFullImageLoad(right);
			if (!needLeft && !needRight) {
				SideBySideIsLoadingImages = false;
				return;
			}

			var cts = new CancellationTokenSource();
			_sideBySideLoadCts = cts;
			var ct = cts.Token;
			SideBySideIsLoadingImages = true;
			bool extendedLog = SettingsFile.Instance.ExtendedFFToolsLogging;

			_ = Task.Run(() => {
				Bitmap? bmpLeft = needLeft ? DecodeHighResPreview(left!, extendedLog, ct) : null;
				if (ct.IsCancellationRequested) return;
				Bitmap? bmpRight = needRight ? DecodeHighResPreview(right!, extendedLog, ct) : null;
				if (ct.IsCancellationRequested) return;

				Dispatcher.UIThread.Post(() => {
					if (ct.IsCancellationRequested || version != _sideBySideLoadVersion) return;
					if (bmpLeft != null && left != null) {
						PutCachedFullImage(left.ItemInfo.Path, bmpLeft);
						SideBySideLeftImage = bmpLeft;
					}
					if (bmpRight != null && right != null) {
						PutCachedFullImage(right.ItemInfo.Path, bmpRight);
						SideBySideRightImage = bmpRight;
					}
					SideBySideIsLoadingImages = false;
				});
			}, ct);
		}

		static bool NeedsFullImageLoad(DuplicateItemVM? item) =>
			item != null &&
			!item.IsTombstone &&
			!item.IsOffline &&
			!string.IsNullOrEmpty(item.ItemInfo.Path) &&
			File.Exists(item.ItemInfo.Path);

		Bitmap? TryGetCachedFullImage(DuplicateItemVM? item) {
			if (item == null || string.IsNullOrEmpty(item.ItemInfo.Path)) return null;
			lock (_sideBySideCacheGate) {
				if (!_sideBySideImageCache.TryGetValue(item.ItemInfo.Path, out var bmp))
					return null;
				_sideBySideImageCacheLru.Remove(item.ItemInfo.Path);
				_sideBySideImageCacheLru.AddFirst(item.ItemInfo.Path);
				return bmp;
			}
		}

		void PutCachedFullImage(string path, Bitmap bmp) {
			lock (_sideBySideCacheGate) {
				if (_sideBySideImageCache.ContainsKey(path)) {
					_sideBySideImageCache[path] = bmp;
					_sideBySideImageCacheLru.Remove(path);
					_sideBySideImageCacheLru.AddFirst(path);
					return;
				}
				_sideBySideImageCache[path] = bmp;
				_sideBySideImageCacheLru.AddFirst(path);
				while (_sideBySideImageCacheLru.Count > SideBySideImageCacheCapacity && _sideBySideImageCacheLru.Last != null) {
					var oldest = _sideBySideImageCacheLru.Last.Value;
					_sideBySideImageCacheLru.RemoveLast();
					_sideBySideImageCache.Remove(oldest);
				}
			}
		}

		static Bitmap? DecodeHighResPreview(DuplicateItemVM item, bool extendedLogging, CancellationToken ct) {
			if (ct.IsCancellationRequested) return null;
			try {
				if (item.ItemInfo.IsImage) {
					return new Bitmap(item.ItemInfo.Path);
				}

				var timestamps = item.ItemInfo.ThumbnailTimestamps;
				TimeSpan position = timestamps.Count > 0
					? timestamps[timestamps.Count / 2]
					: TimeSpan.FromSeconds(Math.Max(0, item.ItemInfo.Duration.TotalSeconds * 0.5));

				var bytes = FfmpegEngine.GetThumbnail(new FfmpegSettings {
					File = item.ItemInfo.Path,
					Position = position,
					GrayScale = 0,
					Fullsize = 1,
				}, extendedLogging);
				if (ct.IsCancellationRequested || bytes == null || bytes.Length == 0)
					return null;
				using var ms = new MemoryStream(bytes);
				return new Bitmap(ms);
			}
			catch {
				return null;
			}
		}
	}
}
