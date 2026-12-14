# bearlp 安装包维护约定

- 每次更新 `Runtime/bearlp.exe`，都要计算新文件的 SHA-256，更新 `diagnostics/station-agent/StationAgent.cs` 中的 `CatalogEngineHash`，并重新构建安装包根目录的 `StationAgent.exe`。
- 同步更新 `package-manifest.json` 中两个 EXE 的 SHA-256，以及 `Runtime.zip` 内的打印引擎。配套模板有变动时，一并更新运行包内对应的模板。
- 交付前核对两个 EXE 的实际 SHA-256 与安装清单一致，确认压缩包内的 `bearlp.exe` 与 `Runtime/bearlp.exe` 一致，并运行新版 `StationAgent.exe --list-templates` 验证目录校验通过。
