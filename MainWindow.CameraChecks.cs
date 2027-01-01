using System.IO;
using System.Text.Json;
using TimStreamTools.Services;

namespace TimStreamTools;

public partial class MainWindow
{
    private async Task RunCameraObsChecks()
    {
        var directory = CheckDirectory();
        Directory.CreateDirectory(directory);
        var service = new ObsCameraService();
        var geometry = new Models.CameraDesignOptions
        {
            PositionX = -196,
            PositionY = -111,
            ScalePercent = 156.5625,
            Mirror = true,
            CropHorizontal = 12,
            CropVertical = 7,
            FrameEnabled = true,
            LutPath = "test.png"
        };
        var appearanceDefaults = Models.CameraDesignDefaults.AppearanceOnly(geometry);
        var resetPreservesGeometry = appearanceDefaults.PositionX == geometry.PositionX
            && appearanceDefaults.PositionY == geometry.PositionY
            && appearanceDefaults.ScalePercent == geometry.ScalePercent
            && appearanceDefaults.Mirror == geometry.Mirror
            && appearanceDefaults.CropHorizontal == geometry.CropHorizontal
            && appearanceDefaults.CropVertical == geometry.CropVertical
            && !appearanceDefaults.FrameEnabled
            && string.IsNullOrWhiteSpace(appearanceDefaults.LutPath);
        if (!resetPreservesGeometry) throw new InvalidOperationException("Сброс оформления изменяет геометрию камеры.");
        var inventory = await service.GetInventoryAsync();
        var result = inventory.Connected
            ? await service.RunIntegrationCheckAsync()
            : new Models.ObsCameraResult(false, inventory.Error ?? "OBS недоступен");
        File.WriteAllText(Path.Combine(directory, "camera-obs-check.json"), JsonSerializer.Serialize(new
        {
            connected = inventory.Connected,
            scene = inventory.SceneName,
            cameras = inventory.Sources.Select(x => x.Name).ToArray(),
            devices = inventory.Devices.Select(x => x.Name).ToArray(),
            success = result.Success,
            resetPreservesGeometry,
            appearancePreservesObsTransform = result.Success,
            obsIsSourceOfPositionAndScale = result.Success,
            unstyledCameraDefaultsToFullFrame = result.Success,
            message = result.Message
        }, new JsonSerializerOptions { WriteIndented = true }));
        if (!result.Success) throw new InvalidOperationException(result.Message);
    }
}
