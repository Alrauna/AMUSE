using nadena.dev.ndmf;
using nadena.dev.ndmf.fluent;

[assembly: ExportsPlugin(typeof(Alrauna.Amuse.Research.Build.BeforeAaoCensus))]

namespace Alrauna.Amuse.Research.Build
{
    internal sealed class BeforeAaoCensus : Plugin<BeforeAaoCensus>
    {
        protected override void Configure()
        {
            if (!BuildCensus.Armed) return;
            InPhase(BuildPhase.Optimizing).BeforePlugin("com.anatawa12.avatar-optimizer")
                .Run("Census before AAO", BuildCensus.BeforeAao);
        }
    }
}
