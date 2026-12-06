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

using Avalonia.Controls;
using Avalonia.Styling;
using VDF.Core.ViewModels;
using VDF.GUI.Data;
using VDF.GUI.ViewModels;
using VDF.GUI.Views;

namespace VDF.GUI.HeadlessTests;

public sealed class SideBySideResultsTests : IDisposable {
	readonly string _folder = Directory.CreateDirectory(
		Path.Combine(Path.GetTempPath(), "vdf-sbs-" + Guid.NewGuid().ToString("N"))).FullName;

	public void Dispose() {
		SettingsFile.Instance.ResultsSideBySideMode = false;
		SettingsFile.Instance.ResultsSideBySideAutoAdvance = true;
		try { Directory.Delete(_folder, true); } catch { }
	}

	DuplicateItemVM AddTempVideo(MainWindowVM vm, Guid group, string name, float similarity, long size, int width, bool best) {
		string path = Path.Combine(_folder, name);
		File.WriteAllBytes(path, new byte[16]);
		int height = width * 9 / 16;
		var item = new DuplicateItemVM(new DuplicateItem {
			Path = path,
			GroupId = group,
			Folder = _folder,
			Similarity = similarity,
			SizeLong = size,
			Duration = TimeSpan.FromSeconds(120),
			FrameSize = $"{width}x{height}",
			FrameSizeInt = width * height,
			Format = "h264",
			AudioFormat = "aac",
			AudioChannel = "stereo",
			Fps = 30f,
			BitRateKbs = best ? 5000 : 1800,
			AudioBitRateKbs = 192,
			DateCreated = new DateTime(2025, 1, 1),
			IsBestSize = best,
			IsBestFrameSize = best,
			IsBestBitRateKbs = best,
			IsBestDuration = true,
		});
		vm.Duplicates.Add(item);
		return item;
	}

	(MainWindowVM Vm, DuplicateItemVM G1Left, DuplicateItemVM G1Right, DuplicateItemVM G2Left, DuplicateItemVM G2Right) CreateTwoGroupVm() {
		var vm = new MainWindowVM();
		Guid g1 = Guid.NewGuid();
		Guid g2 = Guid.NewGuid();
		var g1Left = AddTempVideo(vm, g1, "beach_2025.mp4", 100f, 2_000_000_000, 1920, best: true);
		var g1Right = AddTempVideo(vm, g1, "beach_2025_copy.mp4", 97.5f, 800_000_000, 1280, best: false);
		var g2Left = AddTempVideo(vm, g2, "wedding.mkv", 100f, 3_000_000_000, 3840, best: true);
		var g2Right = AddTempVideo(vm, g2, "wedding_small.mp4", 92.1f, 500_000_000, 854, best: false);
		vm.RebuildResultsList();
		return (vm, g1Left, g1Right, g2Left, g2Right);
	}

	[Fact]
	public Task SideBySideMode_KeepLeft_ChecksRight_AndAutoAdvancesToNextGroup() => HeadlessUi.Run(() => {
		SettingsFile.Instance.ResultsSideBySideAutoAdvance = true;
		SettingsFile.Instance.ResultsSideBySideMode = true;
		var (vm, g1Left, g1Right, g2Left, g2Right) = CreateTwoGroupVm();
		var view = new DuplicateResultsView { DataContext = vm };
		var window = HeadlessUi.Show(view);
		try {
			Assert.True(vm.IsSideBySideMode);
			Assert.True(vm.SideBySideHasGroup);
			Assert.True(vm.SideBySideHasPair);
			Assert.Same(g1Left, vm.SideBySideLeftItem);
			Assert.Same(g1Right, vm.SideBySideRightItem);

			vm.SideBySideKeepLeftCommand.Execute().Subscribe();
			HeadlessUi.Pump();

			Assert.False(g1Left.Checked);
			Assert.True(g1Right.Checked);
			Assert.Same(g2Left, vm.SideBySideLeftItem);
			Assert.Same(g2Right, vm.SideBySideRightItem);

			vm.SideBySideUndoCommand.Execute().Subscribe();
			HeadlessUi.Pump();

			Assert.False(g1Left.Checked);
			Assert.False(g1Right.Checked);
			Assert.Same(g1Left, vm.SideBySideLeftItem);
			Assert.Same(g1Right, vm.SideBySideRightItem);
		}
		finally {
			window.Close();
			SettingsFile.Instance.ResultsSideBySideMode = false;
			SettingsFile.Instance.ResultsSideBySideAutoAdvance = true;
		}
	});

	[Fact]
	public Task SideBySideMode_KeepRight_KeepBoth_DeleteBoth_WorkAsExpected() => HeadlessUi.Run(() => {
		SettingsFile.Instance.ResultsSideBySideAutoAdvance = true;
		SettingsFile.Instance.ResultsSideBySideMode = true;
		var (vm, g1Left, g1Right, g2Left, g2Right) = CreateTwoGroupVm();
		var view = new DuplicateResultsView { DataContext = vm };
		var window = HeadlessUi.Show(view);
		try {
			vm.SideBySideKeepRightCommand.Execute().Subscribe();
			HeadlessUi.Pump();
			Assert.True(g1Left.Checked);
			Assert.False(g1Right.Checked);
			Assert.Same(g2Left, vm.SideBySideLeftItem);

			g2Left.Checked = true;
			g2Right.Checked = true;
			vm.SideBySideKeepBothCommand.Execute().Subscribe();
			HeadlessUi.Pump();
			Assert.False(g2Left.Checked);
			Assert.False(g2Right.Checked);

			vm.SideBySideDeleteBothCommand.Execute().Subscribe();
			HeadlessUi.Pump();
			Assert.True(g2Left.Checked);
			Assert.True(g2Right.Checked);
		}
		finally {
			window.Close();
			SettingsFile.Instance.ResultsSideBySideMode = false;
			SettingsFile.Instance.ResultsSideBySideAutoAdvance = true;
		}
	});

	[Theory]
	[InlineData("Dark")]
	[InlineData("Light")]
	[InlineData("HighContrastDark")]
	[InlineData("HighContrastLight")]
	public Task SideBySideMode_MeetsContrastInAllFourThemes(string theme) => HeadlessUi.Run(() => {
		bool highContrast = theme.StartsWith("HighContrast");
		var variant = highContrast ? ContrastTests.HighContrastVariant(theme) : theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
		SettingsFile.Instance.ResultsSideBySideAutoAdvance = false;
		SettingsFile.Instance.ResultsSideBySideMode = true;

		var (vm, _, _, _, _) = CreateTwoGroupVm();
		var window = new Window {
			Width = 1300,
			Height = 950,
			RequestedThemeVariant = variant,
			Content = new DuplicateResultsView { DataContext = vm },
		};
		window.Show();
		HeadlessUi.Pump();
		try {
			// Exercise checked/marked border + BEST badge + feedback toast at the same time.
			vm.SideBySideKeepLeftCommand.Execute().Subscribe();
			HeadlessUi.Pump();

			foreach (string state in new[] { "at rest", ":pointerover" }) {
				if (state != "at rest")
					ContrastTests.PutInState(window, state);
				var failures = ContrastTests.Measure(window, variant, highContrast ? ContrastTests.Enhanced : null);
				Assert.True(failures.Count == 0,
					$"{failures.Count} contrast failure(s) in Side-by-Side {theme} ({state}):\n  " + string.Join("\n  ", failures));
			}
		}
		finally {
			window.Close();
			SettingsFile.Instance.ResultsSideBySideMode = false;
			SettingsFile.Instance.ResultsSideBySideAutoAdvance = true;
		}
	});

	[Fact]
	public Task SideBySideMode_ControlsAnnounceProperly() => HeadlessUi.Run(() => {
		SettingsFile.Instance.ResultsSideBySideAutoAdvance = false;
		SettingsFile.Instance.ResultsSideBySideMode = true;
		var (vm, _, _, _, _) = CreateTwoGroupVm();
		var window = HeadlessUi.Show(new DuplicateResultsView { DataContext = vm });
		try {
			vm.SideBySideKeepLeftCommand.Execute().Subscribe();
			HeadlessUi.Pump();
			AccessibleNameTests.AssertEverythingIsNamed(window);
		}
		finally {
			window.Close();
			SettingsFile.Instance.ResultsSideBySideMode = false;
			SettingsFile.Instance.ResultsSideBySideAutoAdvance = true;
		}
	});
}
