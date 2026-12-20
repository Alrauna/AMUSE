using System;
using NUnit.Framework;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// The named-skip gate for vendor integration tests. A test that
    /// mutates vendor-owned project state calls <see cref="Require"/>
    /// with its opt-in variable and its disclosure. The gate stops the
    /// test through a named skip unless the variable equals 1, so an
    /// unset gate reads as a skip in the report instead of an
    /// inconclusive assumption.
    /// </summary>
    internal static class VendorOptInGate
    {
        internal const string RealThryLock = "AMUSE_REAL_THRY_LOCK";
        internal const string Poiyomi10032 = "AMUSE_POIYOMI_10_0_32";
        internal static bool QualifyPoiyomi10032 =>
            Environment.GetEnvironmentVariable(Poiyomi10032) == "1";
        internal const string DaoIntegration = "AMUSE_DAO_INTEGRATION";
        internal const string ProductionOrderDispatch =
            "AMUSE_PRODUCTION_ORDER_DISPATCH";
        internal const string RealLacPass = "AMUSE_REAL_LAC_PASS";

        /// <summary>
        /// Gates the merge measurement. It writes fixture assets and
        /// AssetBundles into the project, so it needs a disposable
        /// project.
        /// </summary>
        internal const string MergeMeasurement = "AMUSE_MERGE_MEASUREMENT";

        internal static void Require(string variable, string disclosure)
        {
            if (Environment.GetEnvironmentVariable(variable) == "1")
            {
                return;
            }

            Assert.Ignore(
                "The opt-in variable " + variable + " is not set to 1. "
                + disclosure);
        }
    }
}
