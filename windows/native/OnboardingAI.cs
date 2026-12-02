using System;
using System.Collections.Generic;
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

            var findCodex = window.Action(L.T("查找 Codex"), async () =>
            {
                var found = await window.bridge.Call("codex_detect");
                codex.Text = found.GetString() ?? "";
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
            var codexFields = Stack(codex, Row(findCodex, window.Action(L.T("浏览 Codex……"), () => window.PickLauncher(codex))));
            var harnessFields = Stack(harness, Row(findHarness, window.Action(L.T("浏览 Harness……"), () => window.PickLauncher(harness))));
            var cliFields = Stack(cliModel, effort, Note(L.T("留空使用工具默认设置。")));
            Panel = Stack(provider, apiFields, codexFields, harnessFields, cliFields);

            void ShowFields(string reasoning)
            {
                var useCodex = provider.SelectedIndex == 1;
                var useHarness = provider.SelectedIndex == 2;
                apiFields.Visibility = useCodex || useHarness ? Visibility.Collapsed : Visibility.Visible;
                codexFields.Visibility = useCodex ? Visibility.Visible : Visibility.Collapsed;
                harnessFields.Visibility = useHarness ? Visibility.Visible : Visibility.Collapsed;
                cliFields.Visibility = useCodex || useHarness ? Visibility.Visible : Visibility.Collapsed;
                effort.Items.Clear();
                effort.Items.Add(Option(AT("工具默认", "Tool default", "Predeterminado"), ""));
                if (useCodex) {
                    effort.Items.Add(Option(AT("低", "Low", "Bajo"), "low"));
                    effort.Items.Add(Option(AT("中", "Medium", "Medio"), "medium"));
                }
                effort.Items.Add(Option(AT("高", "High", "Alto"), "high"));
                effort.Items.Add(Option(AT("极高", "Extra high", "Muy alto"), useCodex ? "xhigh" : "max"));
                effort.SelectedIndex = 0;
                foreach (ComboBoxItem item in effort.Items)
                    if (Equals(item.Tag, reasoning)) { effort.SelectedItem = item; break; }
            }
            ShowFields(window.cliReasoning.Text);
            provider.SelectionChanged += (_, _) => ShowFields(SelectedEffort);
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
