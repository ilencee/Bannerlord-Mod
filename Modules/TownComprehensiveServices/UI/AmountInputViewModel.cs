using System;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace TownComprehensiveServices.UI
{
    /// <summary>
    /// 通用金额输入面板的数据源。
    /// 用 GauntletUI 的 EditableTextWidget 绑定 AmountText 字符串，
    /// 确认时解析为 int 并回调业务层；不依赖任何原版菜单输入控件。
    /// </summary>
    public sealed class AmountInputViewModel : ViewModel
    {
        private readonly Action<int> _onConfirm;
        private string _titleText;
        private string _hintText;
        private string _amountText;
        private readonly int _maxValue; // v0.4：上限，用于“最大”按钮与 +100 截断

        public AmountInputViewModel(string title, string hint, int defaultValue, Action<int> onConfirm)
            : this(title, hint, defaultValue, onConfirm, 0)
        {
        }

        public AmountInputViewModel(string title, string hint, int defaultValue, Action<int> onConfirm, int maxValue)
        {
            _titleText = title ?? "输入金额";
            _hintText = hint ?? "";
            _amountText = (defaultValue > 0 ? defaultValue : 0).ToString();
            _onConfirm = onConfirm;
            _maxValue = maxValue > 0 ? maxValue : 0; // 0 = 无上限
            RefreshValues();
        }

        [DataSourceProperty]
        public string TitleText
        {
            get { return _titleText; }
            set
            {
                if (_titleText == value) { return; }
                _titleText = value;
                OnPropertyChangedWithValue(value, "TitleText");
            }
        }

        [DataSourceProperty]
        public string HintText
        {
            get { return _hintText; }
            set
            {
                if (_hintText == value) { return; }
                _hintText = value;
                OnPropertyChangedWithValue(value, "HintText");
            }
        }

        // 与 prefab 中的 EditableTextWidget Text="@AmountText" 双向绑定。
        [DataSourceProperty]
        public string AmountText
        {
            get { return _amountText; }
            set
            {
                if (_amountText == value) { return; }
                _amountText = value;
                OnPropertyChangedWithValue(value, "AmountText");
            }
        }

        [DataSourceProperty]
        public string ConfirmText { get { return "确认"; } }

        [DataSourceProperty]
        public string CancelText { get { return "取消"; } }

        // v0.7.1：+100 按钮已删除，只保留「最大 / 确认 / 取消」。
        [DataSourceProperty]
        public string MaxText { get { return "最大"; } }

        /// <summary>最大：直接填上限；无上限时不改变。</summary>
        public void ExecuteMax()
        {
            if (_maxValue > 0) { AmountText = _maxValue.ToString(); }
        }

        public override void RefreshValues()
        {
            base.RefreshValues();
            OnPropertyChanged("TitleText");
            OnPropertyChanged("HintText");
            OnPropertyChanged("AmountText");
            OnPropertyChanged("ConfirmText");
            OnPropertyChanged("CancelText");
            OnPropertyChanged("MaxText");
        }

        // prefab 中按钮的 Command.Click="ExecuteConfirm"。
        public void ExecuteConfirm()
        {
            int amount;
            if (!int.TryParse(_amountText, out amount) || amount <= 0)
            {
                InformationManager.DisplayMessage(new InformationMessage("请输入大于 0 的整数金额。"));
                return;
            }

            AmountInputScreen.Hide();
            if (_onConfirm != null) { _onConfirm(amount); }
        }

        // prefab 中按钮的 Command.Click="ExecuteCancel"；Esc 也走这里。
        public void ExecuteCancel()
        {
            AmountInputScreen.Hide();
        }

        // 关闭按钮复用同一命令。
        public void Close()
        {
            ExecuteCancel();
        }
    }
}
