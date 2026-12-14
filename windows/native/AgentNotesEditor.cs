using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BensonMail;
sealed partial class MainWindow
{
    async Task ShowAgentNotes()
    {
        var notes = await AgentCall("agent_notes");
        var memory = new TextBox { Header = "memory.md", Text = JsonText(notes, "memory.md"), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 180 };
        var instructions = new TextBox { Header = "agent.md", Text = JsonText(notes, "agent.md"), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 180 };
        var status = Note(notes.TryGetProperty("errors", out var noteErrors) && noteErrors.ValueKind == System.Text.Json.JsonValueKind.Object && noteErrors.EnumerateObject().MoveNext() ? noteErrors.ToString() : "");
        var saveMemory = new Button { Content = AT("保存记忆", "Save memory", "Guardar memoria") };
        var saveInstructions = new Button { Content = AT("保存指令", "Save instructions", "Guardar instrucciones") };
        var working = false;
        var memoryRevision = JsonText(notes, "memory.md_revision");
        var instructionRevision = JsonText(notes, "agent.md_revision");
        async Task Save(string name, string text) {
            if (working) return;
            working = true; saveMemory.IsEnabled = saveInstructions.IsEnabled = false;
            try {
                notes = await AgentCall("agent_notes_save", ("name", name), ("text", text), ("revision", name == "memory.md" ? memoryRevision : instructionRevision));
                if (name == "memory.md") memoryRevision = JsonText(notes, "memory.md_revision");
                else instructionRevision = JsonText(notes, "agent.md_revision");
                status.Text = AT("已保存", "Saved", "Guardado");
            } catch (Exception error) { status.Text = error.Message; PresentError(error.Message); }
            finally { working = false; saveMemory.IsEnabled = saveInstructions.IsEnabled = true; }
        }
        saveMemory.Click += async (_, _) => await Save("memory.md", memory.Text);
        saveInstructions.Click += async (_, _) => await Save("agent.md", instructions.Text);
        var dialog = new ContentDialog { XamlRoot = layout.XamlRoot,
            Title = AT("记忆与指令", "Memory & instructions", "Memoria e instrucciones"), CloseButtonText = L.T("关闭"),
            Content = Scroll(Stack(Note(AT("memory.md 保存长期记忆，agent.md 保存自定义指令；新对话自动载入，修改后下一轮生效。", "memory.md stores memory and agent.md stores custom instructions. New chats load them automatically; changes apply next turn.", "memory.md guarda memoria y agent.md instrucciones. Se cargan al iniciar chats y los cambios se aplican en el siguiente turno.")), memory, saveMemory, instructions, saveInstructions, status)) };
        dialog.Closing += (_, args) => { if (working) args.Cancel = true; };
        await dialog.ShowAsync();
    }
}
