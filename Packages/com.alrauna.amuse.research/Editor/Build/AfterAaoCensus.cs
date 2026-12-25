using nadena.dev.ndmf;
using nadena.dev.ndmf.fluent;

[assembly: ExportsPlugin(typeof(Alrauna.Amuse.Research.Build.AfterAaoCensus))]

namespace Alrauna.Amuse.Research.Build
{
    internal sealed class AfterAaoCensus : Plugin<AfterAaoCensus>
    {
        protected override void Configure()
        {
            if (!BuildCensus.Armed) return;
            InPhase(BuildPhase.Optimizing).AfterPlugin("com.anatawa12.avatar-optimizer")
                .Run("Census after AAO", BuildCensus.AfterAao);
        }
    }
}
