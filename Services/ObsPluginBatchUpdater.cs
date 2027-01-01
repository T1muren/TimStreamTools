namespace TimStreamTools.Services;

internal sealed record ObsPluginBatchEvent(ObsPluginInstallation Plugin, string Stage, string Message,
    ObsPluginRelease? Release = null, ObsPluginDownload? Download = null);
internal sealed record ObsPluginBatchOutcome(string Name, string State, string Message);
internal sealed record ObsPluginBatchResult(IReadOnlyList<ObsPluginBatchOutcome> Outcomes, bool Stopped);

// A serial queue: the next package is not downloaded until the previous installer has exited.
// Injectable boundaries let checks exercise sequencing without running any real installer.
internal sealed class ObsPluginBatchUpdater(
    ObsPluginManager manager,
    Func<ObsPluginDownload, ObsPluginInstallation, string, Task<string>>? install = null,
    Func<string, IReadOnlyList<ObsPluginInstallation>>? inventory = null,
    Action<string>? ensureReady = null)
{
    private readonly Func<ObsPluginDownload, ObsPluginInstallation, string, Task<string>> _install = install ?? ObsPluginManager.InstallAsync;
    private readonly Func<string, IReadOnlyList<ObsPluginInstallation>> _inventory = inventory ?? ObsPluginManager.Inventory;
    private readonly Action<string> _ensureReady = ensureReady ?? EnsureReady;

    private static void EnsureReady(string root)
    {
        if (!ObsPluginManager.IsObsRoot(root)) throw new InvalidOperationException("Сначала выберите установленный OBS.");
        if (ObsPluginManager.ObsRunning()) throw new InvalidOperationException("Закройте OBS перед обновлением плагинов. Программа сама OBS не закрывает.");
        if (ObsPluginManager.IsPortable(root)) throw new InvalidOperationException("Для портативного OBS используйте ZIP-пакеты и ручную установку, чтобы установщик не выбрал другой OBS.");
    }
    internal async Task<ObsPluginBatchResult> RunAsync(string root, string obsVersion,
        IReadOnlyList<ObsPluginInstallation> plugins, Action<ObsPluginBatchEvent> report, CancellationToken token)
    {
        _ensureReady(root);
        var results = new List<ObsPluginBatchOutcome>();
        var stopped = false;
        foreach (var original in plugins.Where(plugin => plugin.DllPath is not null && ObsPluginManager.Catalog.Contains(plugin.Definition))
                     .DistinctBy(plugin => plugin.Definition.Dll, StringComparer.OrdinalIgnoreCase))
        {
            var plugin = original;
            ObsPluginRelease? release = null;
            void Emit(string stage, string message, ObsPluginDownload? download = null) => report(new(plugin, stage, message, release, download));
            void Finish(string state, string message) { results.Add(new(plugin.Name, state, message)); Emit(state, message); }
            try
            {
                token.ThrowIfCancellationRequested();
                // Re-read versions to avoid a downgrade if something was updated outside this queue.
                var currentInstallation = _inventory(root).FirstOrDefault(item => item.Definition.Dll == original.Definition.Dll);
                if (currentInstallation?.DllPath is null) { Finish("Skipped", "Плагин больше не установлен; пропущен."); continue; }
                plugin = currentInstallation;
                Emit("Checking", "Проверяем официальный выпуск…");
                release = await manager.CheckAsync(plugin.Definition, token);
                var comparison = ObsPluginManager.UpdateStatus(plugin, release);
                if (comparison == "Сравните версии")
                { Finish("Skipped", "Версию DLL не удалось сравнить с выпуском автора. Проверьте обновление вручную."); continue; }
                if (comparison != "Есть обновление")
                {
                    Finish("Current", "Обновление не требуется."); continue;
                }
                var legacy = release.Assets.Any(asset => asset.Name.Contains("legacy", StringComparison.OrdinalIgnoreCase));
                var asset = release.Assets.Where(asset => asset.IsInstaller && ObsPluginManager.CompatibleAsset(asset.Name, obsVersion, legacy))
                    .OrderBy(asset => asset.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
                if (asset is null) { Finish("Skipped", "Нет подходящего EXE/MSI. ZIP устанавливается вручную."); continue; }
                _ensureReady(root);
                Emit("Downloading", "Подключаемся к серверу загрузки…");
                var download = await manager.DownloadAsync(plugin.Definition, release, asset,
                    new ForwardProgress(text => Emit("Downloading", text)), token);
                Emit("Downloaded", "Пакет скачан и проверен.", download);
                token.ThrowIfCancellationRequested();
                _ensureReady(root);
                var beforeInstall = _inventory(root).FirstOrDefault(item => item.Definition.Dll == plugin.Definition.Dll);
                if (beforeInstall?.DllPath is null) { Finish("Skipped", "Плагин удалён во время загрузки; установка пропущена."); continue; }
                if (ObsPluginManager.UpdateStatus(beforeInstall, release) != "Есть обновление")
                { Finish("Current", "Версия изменилась во время загрузки. Установка не требуется; понижение версии не выполняется."); continue; }
                plugin = beforeInstall;
                Emit("Installing", "Создаём резервную копию и запускаем установщик. Дождитесь его завершения…");
                var backup = await _install(download, plugin, root);
                var actual = _inventory(root).FirstOrDefault(item => item.Definition.Dll == plugin.Definition.Dll);
                var current = ObsPluginManager.NumericVersion(actual?.Version);
                var expected = ObsPluginManager.NumericVersion(release.Tag);
                if (actual?.DllPath is null || current is null || expected is null || current < expected)
                {
                    Finish("Unconfirmed", "Установщик завершён, но новая версия DLL не подтверждена. Очередь остановлена; проверьте установку. Копия: " + backup);
                    stopped = true; break;
                }
                plugin = actual;
                Finish("Updated", "Обновлено до " + actual.Version + ". Резервная копия: " + backup);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            { Finish("Cancelled", "Очередь остановлена пользователем."); stopped = true; break; }
            catch (Exception ex)
            {
                Finish("Failed", ex.GetBaseException().Message);
                // Do not cascade installations after a failed installer or a newly started OBS.
                stopped = true; break;
            }
            if (token.IsCancellationRequested) { stopped = true; break; }
        }
        return new(results, stopped);
    }
    private sealed class ForwardProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }
}
