import SwiftUI
import Foundation
import Darwin

private typealias ModelPickerState<Value> = SwiftUI.State<Value>

struct CodexModelPicker: View {
    let path: String
    var offline = false
    @Binding var model: String
    @Binding var effort: String
    @ModelPickerState private var codexModels: [CodexModelChoice] = []
    @ModelPickerState private var loadingCodexModels = false
    @ModelPickerState private var codexModelError = ""
    @ModelPickerState private var requestID = UUID()
    private struct CodexModelChoice: Decodable, Identifiable { let id: String; let name: String; let efforts: [String] }
    private struct CodexModelCatalog: Decodable { let models: [CodexModelChoice]?; let error: String? }
    nonisolated private static func fetchModels(path: String) -> Result<[CodexModelChoice], Error> {
        do {
            let process = Process(); process.executableURL = ServiceInstaller.worker
            let errors = WorkerStderrCapture()
            defer { _ = errors.finish() }
            process.arguments = ["--codex-models"]
            let input = Pipe(), output = Pipe()
            process.standardInput = input; process.standardOutput = output; process.standardError = errors.pipe
            let finished = DispatchSemaphore(value: 0)
            process.terminationHandler = { _ in finished.signal() }
            try process.run()
            input.fileHandleForWriting.write(try JSONSerialization.data(withJSONObject: ["codex_path": path]))
            try input.fileHandleForWriting.close()
            if finished.wait(timeout: .now() + 35) == .timedOut {
                process.terminate()
                if finished.wait(timeout: .now() + 2) == .timedOut {
                    _ = Darwin.kill(process.processIdentifier, SIGKILL)
                    _ = finished.wait(timeout: .now() + 2)
                }
                let exit: Int32 = process.isRunning ? -1 : process.terminationStatus
                throw NSError(domain: "Codex", code: Int(exit), userInfo: [NSLocalizedDescriptionKey:
                    MA("获取模型列表超时。", "Loading the model list timed out.", "Se agotó el tiempo para cargar los modelos.")
                    + " [stage=model_list; TIMEOUT=true; EXIT=" + (process.isRunning ? "running" : String(exit)) + "]"])
            }
            let bytes = output.fileHandleForReading.readDataToEndOfFile()
            let facts = " " + WorkerDiagnostics.processExit(process) + errors.finish()
            let result: CodexModelCatalog
            do { result = try JSONDecoder().decode(CodexModelCatalog.self, from: bytes) }
            catch {
                throw NSError(domain: "Codex", code: Int(process.terminationStatus), userInfo: [NSLocalizedDescriptionKey:
                    MA("模型列表后台返回了无效响应。", "The model catalog worker returned an invalid response.", "El proceso del catálogo de modelos devolvió una respuesta no válida.") + " [stage=model_list] " + WorkerDiagnostics.nativeError(error) + facts])
            }
            if let error = result.error {
                throw NSError(domain: "Codex", code: Int(process.terminationStatus), userInfo: [NSLocalizedDescriptionKey: error + facts])
            }
            guard process.terminationStatus == 0, let models = result.models else {
                throw NSError(domain: "Codex", code: Int(process.terminationStatus), userInfo: [NSLocalizedDescriptionKey:
                    MA("模型列表后台未返回模型数据。", "The model catalog worker returned no model data.", "El proceso del catálogo no devolvió datos de modelos.") + " [stage=model_list]" + facts])
            }
            return .success(models)
        } catch {
            return .failure(NSError(domain: "Codex", code: 1, userInfo: [NSLocalizedDescriptionKey: "[stage=model_list] " + WorkerDiagnostics.nativeError(error)]))
        }
    }
    @MainActor private func loadCodexModels() async {
        guard !offline else { return }
        let token = UUID(); requestID = token
        loadingCodexModels = true; codexModelError = ""
        let path = path
        let result = await Task.detached(priority: .utility) { Self.fetchModels(path: path) }.value
        guard requestID == token else { return }
        switch result { case .success(let models): codexModels = models
        case .failure(let error):
            codexModelError = error.localizedDescription
            ErrorPresentation.shared.show(codexModelError)
        }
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
