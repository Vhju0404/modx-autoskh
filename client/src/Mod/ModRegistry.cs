using ModKit;
using Mod.Core;
using Mod.Skh;

namespace Mod
{
    public static class ModRegistry
    {
        public static void RegisterSelfTests()
        {
            ModSelfTest.ExtraPluginTests = SkhSelfTest.Run;
        }

        public static void RegisterAll()
        {
            ModSelfTest.ExtraPluginTests = SkhSelfTest.Run;
            ModHost.Register(SessionGuard.Instance);
            ModHost.Register(CaptchaSender.Instance);
            ModHost.Register(SurvivalGuard.Instance);
            ModHost.Register(MapRouter.Instance);
            ModHost.Register(SkhPlugin.Instance);
            ModHost.Register(DevPilot.Instance);
        }
    }
}
