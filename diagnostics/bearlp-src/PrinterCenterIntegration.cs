using System;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;

namespace bearlp
{
    internal static class PrinterCenterIntegration
    {
        // CLI and station processes never opt in to desktop user preferences.
        internal static bool DesktopCalibrationEnabled;

        internal static PrinterCalibrationSnapshot Resolve(LabelSpec spec, string queue)
        {
            if (!DesktopCalibrationEnabled) return null;
            var profiles = new PrinterProfileStore().Load();
            if (!profiles.Profiles.Any(p => p.Enabled && string.Equals(p.QueueName.Trim(), (queue ?? "").Trim(), StringComparison.OrdinalIgnoreCase) &&
                Math.Abs(p.OutputWidthMm - spec.PrintWidthMm) < 0.001 && Math.Abs(p.OutputHeightMm - spec.PrintHeightMm) < 0.001)) return null;
            var device = Inspect(spec, queue);
            var profile = PrinterProfileStore.Find(profiles, queue, spec.PrintWidthMm, spec.PrintHeightMm, device.DpiX, device.DpiY, device.DeviceFingerprint, device.PaperWidthMm, device.PaperHeightMm, device.Landscape);
            return profile == null ? null : PrinterCalibrationSnapshot.Create(queue, device.DeviceFingerprint, spec.PrintWidthMm, spec.PrintHeightMm,
                profile.DpiX, profile.DpiY, profile.OffsetXMm, profile.OffsetYMm, profile.Id, profile.DriverPaperWidthMm, profile.DriverPaperHeightMm, profile.DriverLandscape);
        }

        internal static PrinterDeviceInfo Inspect(LabelSpec spec, string queue)
        {
            var result = new PrinterCenterService().InspectAsync(queue, spec, CancellationToken.None).GetAwaiter().GetResult();
            if (result == null || result.Status != "ok" || result.Device == null || !result.Device.Available)
                throw new InvalidOperationException("无法重新确认校准所绑定的打印机，未应用校准。请打开打印机中心重新检查。" + (result?.Message ?? ""));
            return result.Device;
        }

        internal static void Verify(PrinterCalibrationSnapshot calibration, LabelSpec spec, string queue)
        {
            if (calibration == null) return;
            var device = Inspect(spec, queue);
            PrinterCalibration.ValidateMatch(calibration, queue, device.DeviceFingerprint, spec.PrintWidthMm, spec.PrintHeightMm, device.DpiX, device.DpiY);
            PrinterCalibration.ValidateDriverPaper(calibration, device.PaperWidthMm, device.PaperHeightMm, device.Landscape);
        }

        internal static void Record(PrintHistoryRecord history, PrinterCalibrationSnapshot calibration)
        {
            if (calibration == null) return;
            history.CalibrationProfileId = calibration.ProfileId;
            history.CalibrationOffsetXMm = calibration.OffsetXMm;
            history.CalibrationOffsetYMm = calibration.OffsetYMm;
            history.CalibrationDpiX = calibration.DpiX; history.CalibrationDpiY = calibration.DpiY;
            history.CalibrationSha256 = PrintHistoryStore.Digest(new JavaScriptSerializer().Serialize(calibration));
            new PrintHistoryStore().Save(history);
        }
    }
}
