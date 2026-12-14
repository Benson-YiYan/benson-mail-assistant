using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BensonMail;

sealed partial class MainWindow
{
    sealed class OnboardingAI
    {
        readonly ComboBox provider = new() { Header = L.T("分析方式"), HorizontalAlignment = HorizontalAlignment.Stretch };
        readonly TextBox apiAddress = new() { Header = L.T("AI 基础地址"), PlaceholderText = L.T("基础地址，例如 https://服务商地址/v1") };
        readonly TextBox apiModel = new() { Header = L.T("AI 模型名"), PlaceholderText = L.T("模型名（按服务商提供的名称填写）") };
        internal readonly PasswordBox Key = new() { Header = "API Key", PlaceholderText = L.T("API Key；留空保留此地址已保存的 Key") };
        readonly TextBox harness = new() { Header = L.T("dsh 路径；留空自动查找") };
        readonly TextBox codex = new() { Header = L.T("Codex 启动器"), PlaceholderText = L.T("留空使用已保存的 Codex 启动器") };
        readonly TextBox cliModel = new() { Header = L.T("CLI 模型名"), PlaceholderText = L.T("留空使用工具默认设置") };
        readonly ComboBox effort = new() { Header = L.T("思考等级"), HorizontalAlignment = HorizontalAlignment.Stretch };
        readonly ComboBox codexModels = new() { Header = AT("模型", "Model", "Modelo"), HorizontalAlignment = HorizontalAlignment.Stretch };
        readonly TextBlock codexModelStatus = new() { TextWrapping = TextWrapping.Wrap };
        readonly Dictionary<string, string[]> codexEfforts = new();
        bool loadingModels, syncingChoices;
        string reasoningValue = "";
        readonly bool enterToSend;
        internal StackPanel Panel { get; }

        internal OnboardingAI(MainWindow window)
        {
            provider.Items.Add(L.T("API（无需安装 Codex）"));
            provider.Items.Add(L.T("Codex（使用已登录的应用）"));
            provider.Items.Add(L.T("DeepSeek Harness（使用已安装的应用）"));
            provider.SelectedIndex = Math.Max(0, window.provider.SelectedIndex);
            apiAddress.Text = window.apiBase.Text;
            apiModel.Text = window.model.Text;
            harness.Text = window.harnessPath.Text;
            cliModel.Text = window.cliModel.Text;
            enterToSend = window.chatEnterToSendSetting.IsOn;
            reasoningValue = window.cliReasoning.Text;

            var findCodex = window.Action(L.T("查找 Codex"), async () =>
            {
                var found = await window.bridge.Call("codex_detect");
                codex.Text = found.GetString() ?? "";
                await RefreshModels(window);
            });
            var findHarness = window.Action(L.T("检测 Harness"), async () =>
            {
                var found = await window.bridge.Call("harness_detect", new { path = harness.Text });
                harness.Text = found.GetString() ?? "";
            });
            var apiFields = Stack(apiAddress, apiModel, Key, Note(L.Bootstrap(
                "支持 OpenAI 兼容的 Chat Completions 接口。API Key 由 Windows 加密保存。",
                "Supports OpenAI-compatible Chat Completions. Windows encrypts the API key at rest.",
                "Compatible con Chat Completions de OpenAI. Windows cifra la clave de API al guardarla.")));
            var codexFields = Stack(codex, Row(findCodex, window.Action(L.T("浏览 Codex……"), async () => { await window.PickLauncher(codex); await RefreshModels(window); })));
            var harnessFields = Stack(harness, Row(findHarness, window.Action(L.T("浏览 Harness……"), () => window.PickLauncher(harness))));
            var codexModelFields = Stack(codexModels,
                window.Action(AT("刷新模型列表", "Refresh models", "Actualizar modelos"), () => RefreshModels(window)), codexModelStatus);
            var cliFields = Stack(codexModelFields, cliModel, effort, Note(L.T("留空使用工具默认设置")));
            Panel = Stack(provider, apiFields, codexFields, harnessFields, cliFields);

            void ShowFields()
            {
                var useCodex = provider.SelectedIndex == 1;
                var useHarness = provider.SelectedIndex == 2;
                apiFields.Visibility = useCodex || useHarness ? Visibility.Collapsed : Visibility.Visible;
                codexFields.Visibility = useCodex ? Visibility.Visible : Visibility.Collapsed;
                harnessFields.Visibility = useHarness ? Visibility.Visible : Visibility.Collapsed;
                cliFields.Visibility = useCodex || useHarness ? Visibility.Visible : Visibility.Collapsed;
                codexModelFields.Visibility = useCodex ? Visibility.Visible : Visibility.Collapsed;
                cliModel.Visibility = useHarness ? Visibility.Visible : Visibility.Collapsed;
                SyncModels();
                if (useCodex) _ = RefreshModels(window);
            }
            codexModels.SelectionChanged += (_, _) => {
                if (syncingChoices || codexModels.SelectedItem is not ComboBoxItem item) return;
                cliModel.Text = item.Tag as string ?? "";
                reasoningValue = "";
                SyncEfforts();
            };
            effort.SelectionChanged += (_, _) => {
                if (!syncingChoices) reasoningValue = SelectedEffort;
            };
            ShowFields();
            provider.SelectionChanged += (_, _) => {
                reasoningValue = "";
                ShowFields();
            };
            codex.LostFocus += (_, _) => { if (provider.SelectedIndex == 1) _ = RefreshModels(window); };
        }

        async Task RefreshModels(MainWindow window)
        {
            if (loadingModels) return;
            loadingModels = true;
            var requestedPath = codex.Text;
            codexModelStatus.Text = AT("正在获取…", "Loading…", "Cargando…");
            try {
                var result = await window.bridge.Call("codex_models", new { codex_path = requestedPath });
                // Do not apply a response for a launcher changed during the request.
                if (codex.Text != requestedPath) return;
                syncingChoices = true;
                codexModels.Items.Clear(); codexEfforts.Clear();
                codexModels.Items.Add(Option(AT("使用 CLI 默认模型", "Use CLI default model", "Usar modelo predeterminado de CLI"), ""));
                foreach (var item in result.GetProperty("models").EnumerateArray()) {
                    var id = item.GetProperty("id").GetString() ?? "";
                    codexModels.Items.Add(Option(item.GetProperty("name").GetString() ?? id, id));
                    codexEfforts[id] = item.GetProperty("efforts").EnumerateArray().Select(e => e.GetString() ?? "").ToArray();
                }
                SyncModels(); codexModelStatus.Text = "";
            } catch (Exception error) { codexModelStatus.Text = error.Message; window.PresentError(error.Message); }
            finally {
                syncingChoices = false; loadingModels = false;
                if (codex.Text != requestedPath && provider.SelectedIndex == 1) _ = RefreshModels(window);
            }
        }

        void SyncModels()
        {
            syncingChoices = true;
            if (codexModels.Items.Count == 0)
                codexModels.Items.Add(Option(AT("使用 CLI 默认模型", "Use CLI default model", "Usar modelo predeterminado de CLI"), ""));
            var selected = codexModels.Items.OfType<ComboBoxItem>().FirstOrDefault(item => Equals(item.Tag, cliModel.Text));
            if (selected == null) {
                selected = Option(cliModel.Text + " (" + AT("未验证", "Unverified", "Sin verificar") + ")", cliModel.Text);
                codexModels.Items.Add(selected);
            }
            codexModels.SelectedItem = selected;
            SyncEfforts(); syncingChoices = false;
        }

        void SyncEfforts()
        {
            var previousSync = syncingChoices;
            syncingChoices = true;
            effort.Items.Clear();
            effort.Items.Add(Option(AT("工具默认", "Tool default", "Predeterminado"), ""));
            if (provider.SelectedIndex == 1) {
                if (codexEfforts.TryGetValue(cliModel.Text, out var available))
                    foreach (var value in available) effort.Items.Add(Option(value, value));
            } else {
                effort.Items.Add(Option(AT("高", "High", "Alto"), "high"));
                effort.Items.Add(Option(AT("极高", "Extra high", "Muy alto"), "max"));
            }
            var selected = effort.Items.OfType<ComboBoxItem>().FirstOrDefault(item => Equals(item.Tag, reasoningValue));
            if (selected == null) {
                selected = Option(reasoningValue + " (" + AT("未验证", "Unverified", "Sin verificar") + ")", reasoningValue);
                effort.Items.Add(selected);
            }
            effort.SelectedItem = selected; syncingChoices = previousSync;
        }

        static ComboBoxItem Option(string label, string value) => new() { Content = label, Tag = value };
        string SelectedEffort => (effort.SelectedItem as ComboBoxItem)?.Tag as string ?? "";

        internal Dictionary<string, object?> Values()
        {
            var chosen = provider.SelectedIndex == 1 ? "codex" : provider.SelectedIndex == 2 ? "deepseek_harness" : "api";
            var values = new Dictionary<string, object?> {
                ["ai_provider"] = chosen, ["api_base"] = apiAddress.Text, ["api_model"] = apiModel.Text,
                ["key"] = chosen == "api" ? Key.Password : "", ["harness_path"] = harness.Text,
                ["cli_model"] = cliModel.Text.Trim(), ["cli_reasoning_effort"] = SelectedEffort,
                ["chat_enter_to_send"] = enterToSend
            };
            if (chosen == "codex") values["codex_path"] = codex.Text;
            return values;
        }

        internal void UseFixtureAPI(string address, string model, string key)
        {
            provider.SelectedIndex = 0;
            apiAddress.Text = address;
            apiModel.Text = model;
            Key.Password = key;
        }
    }
}
