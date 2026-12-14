using System;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Hi3Helper.Plugin.Core.Management;

namespace Hi3Helper.Plugin.Endfield.Management.PresetConfig
{
    /// <summary>
    /// Compatibility alias mapping upstream Xel-Launcher's EndfieldGooglePlayPresetConfig
    /// to public Hi3Helper.Plugin.Hypergryph's EndfieldPlayPresetConfig.
    /// </summary>
    public class EndfieldGooglePlayPresetConfig : EndfieldPlayPresetConfig
    {
    }
}

namespace Hi3Helper.Hypergryph.Core.Management
{
    public readonly record struct HgPendingIdentity(string AppCode, string Channel, string SubChannel);

    /// <summary>
    /// Compatibility shim bridging upstream Xel-Launcher's HgGameMaintenance calls
    /// to public Hi3Helper.Plugin.Hypergryph's HgGameRepairer / HgGameManager APIs.
    /// </summary>
    public static class HgGameMaintenance
    {
        public static bool HasPendingUpdate(string installPath) => false;

        public static HgPendingIdentity? GetPendingIdentity(string installPath) => null;

        public static async Task RepairAsync(
            HttpClient httpClient,
            HgGameManager manager,
            string installPath,
            InstallProgressDelegate progress,
            InstallProgressStateDelegate report,
            CancellationToken ct)
        {
            if (manager == null)
                throw new ArgumentNullException(nameof(manager));

            var initMethod = typeof(HgGameManager).GetMethod(
                "InitAsyncInner",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (initMethod != null)
            {
                var initTaskObj = initMethod.Invoke(manager, new object[] { true, ct, true, installPath });
                if (initTaskObj is Task<int> initTask)
                {
                    int code = await initTask.ConfigureAwait(false);
                    if (code != 0)
                        throw new InvalidOperationException("Cannot obtain game resource information for verification.");
                }
            }

            var urlMethod = typeof(HgGameManager).GetMethod(
                "GetFullResourceBaseUrl",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            string baseUrl = urlMethod?.Invoke(manager, new object[] { installPath }) as string;

            report?.Invoke(InstallProgressState.Preparing);
            var repairer = new HgGameRepairer(httpClient, baseUrl, installPath);
            await repairer.StartRepairAsync(progress, report, ct).ConfigureAwait(false);
            report?.Invoke(InstallProgressState.Completed);
        }
    }
}
