using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.Library;
using TaleWorlds.ScreenSystem;

namespace AutoTrader.GUI
{
    internal class AutoTradeMainMenuGauntletScreen : ScreenBase
    {
		private GauntletLayer _gauntletLayer;
		private AutoTraderMenuViewModel _viewModel;
		private GauntletMovieIdentifier _movieId;

		public AutoTradeMainMenuGauntletScreen()
		{
		}

		protected override void OnInitialize()
		{
			base.OnInitialize();
			this._viewModel = new AutoTraderMenuViewModel(null);

			// Add and configure layers
			this._gauntletLayer = new GauntletLayer("GauntletLayer", 1, false);
			this._movieId = this._gauntletLayer.LoadMovie("AutoTraderConfigScreen", this._viewModel);
			this._gauntletLayer.InputRestrictions.SetInputRestrictions(true, InputUsageMask.All);

			base.AddLayer(this._gauntletLayer);
		}

		protected override void OnFinalize()
		{
			// Cleanup
			base.OnFinalize();
			if (this._gauntletLayer != null)
			{
				// 显式释放 movie：只 RemoveLayer 会让 widget 树滞留在内存里。
				if (this._movieId != null)
				{
					try { this._gauntletLayer.ReleaseMovie(this._movieId); } catch (System.Exception) { }
				}
				base.RemoveLayer(this._gauntletLayer);
			}

			this._gauntletLayer = null;
			this._viewModel = null;
			this._movieId = null;
		}
	}
}
