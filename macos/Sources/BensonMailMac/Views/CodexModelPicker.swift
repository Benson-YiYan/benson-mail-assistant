import SwiftUI
import Foundation

private typealias ModelPickerState<Value> = SwiftUI.State<Value>

struct CodexModelPicker: View {
    let path: String
    @Binding var model: String
    @Binding var effort: String
    @ModelPickerState private var codexModels: [CodexModelChoice] = []
    @ModelPickerState private var loadingCodexModels = false
    @ModelPickerState private var codexModelError = ""
    @ModelPickerState private var requestID = UUID()
    private struct CodexModelChoice: Decodable, Identifiable { let id: String; let name: String; let efforts: [String] }
    private struct CodexModelCatalog: Decodable { let models: [CodexModelChoice]?; let error: String? }
    private func loadCodexModels() async {
        let token = UUID(); requestID = token
        loadingCodexModels = true; codexModelError = ""
        let path = path
        let result: Result<[CodexModelChoice], Error> = await Task.detached {
            do {
                let process = Process(); process.executableURL = ServiceInstaller.worker
                process.arguments = ["--codex-models"]
                let input = Pipe(), output = Pipe()
                process.standardInput = input; process.standardOutput = output; process.standardError = FileHandle.nullDevice
                try process.run()
                input.fileHandleForWriting.write(try JSONSerialization.data(withJSONObject: ["codex_path": path]))
                try input.fileHandleForWriting.close()
                let bytes = output.fileHandleForReading.readDataToEndOfFile(); process.waitUntilExit()
                let result = try JSONDecoder().decode(CodexModelCatalog.self, from: bytes)
                if let error = result.error { throw NSError(domain: "Codex", code: Int(process.terminationStatus), userInfo: [NSLocalizedDescriptionKey: error]) }
                return .success(result.models ?? [])
            } catch { return .failure(error) }
        }.value
        guard requestID == token else { return }
        switch result { case .success(let models): codexModels = models
        case .failure(let error): codexModelError = error.localizedDescription }
        loadingCodexModels = false
    }
    var body: some View {
        VStack(alignment: .leading) {
                    Picker(MA("模型", "Model", "Modelo"), selection: Binding(get: { model }, set: { model = $0; effort = "" })) {
                        Text(MA("使用 CLI 默认模型", "Use CLI default model", "Usar modelo predeterminado de CLI")).tag("")
                        if !model.isEmpty && !codexModels.contains(where: { $0.id == model }) {
                            Text(model + " (" + MA("未验证", "Unverified", "Sin verificar") + ")").tag(model)
                        }
                        ForEach(codexModels) { model in Text(model.name).tag(model.id) }
                    }.task(id: path) { await loadCodexModels() }
                    Button(loadingCodexModels ? MA("正在获取…", "Loading…", "Cargando…") : MA("刷新模型列表", "Refresh models", "Actualizar modelos")) { Task { await loadCodexModels() } }.disabled(loadingCodexModels)
                    if !codexModelError.isEmpty { Text(codexModelError).font(.caption).foregroundStyle(.red) }
            Picker(MA("思考等级", "Reasoning effort", "Nivel de razonamiento"), selection: $effort) {
                Text(MA("工具默认", "Tool default", "Predeterminado")).tag("")
                if !effort.isEmpty && !(codexModels.first(where: { $0.id == model })?.efforts.contains(effort) ?? false) {
                    Text(effort + " (" + MA("未验证", "Unverified", "Sin verificar") + ")").tag(effort)
                }
                ForEach(codexModels.first(where: { $0.id == model })?.efforts ?? [], id: \.self) { item in Text(item).tag(item) }
            }
        }
    }
}
