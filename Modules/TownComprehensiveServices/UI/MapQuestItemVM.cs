using TaleWorlds.Library;

namespace TownComprehensiveServices.UI
{
    /// <summary>大地图左下角常驻面板：单个已接取任务的展示项。</summary>
    public sealed class MapQuestItemVM : ViewModel
    {
        private readonly string _title;
        private readonly string _place;
        private readonly string _reward;

        public MapQuestItemVM(string title, string place, string reward)
        {
            _title = title;
            _place = place;
            _reward = reward;
        }

        [DataSourceProperty] public string Title { get { return _title; } }
        [DataSourceProperty] public string Place { get { return _place; } }
        [DataSourceProperty] public string Reward { get { return _reward; } }
    }
}
