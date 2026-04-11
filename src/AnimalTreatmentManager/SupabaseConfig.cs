namespace AnimalTreatmentManager;

/// <summary>
/// Read-only Supabase credentials embedded in the Manager at build time.
/// </summary>
/// <remarks>
/// <para>
/// The <see cref="PublishableKey"/> (Supabase "anon" key) is intentionally public — it is safe
/// to ship inside the application binary, the same way a Firebase <c>apiKey</c> or a Stripe
/// publishable key is.  Row Level Security policies on the Supabase project restrict what this
/// key can read or write.
/// </para>
/// <para>
/// The secret <c>SUPABASE_API_KEY</c> (service-role key) and <c>SUPABASE_PASSWORD</c> must
/// never appear here.  Those credentials live only in <c>AnimalTreatmentManager.DataLoader</c>,
/// which loads them from the operator's <c>.env</c> file.
/// </para>
/// </remarks>
internal static class SupabaseConfig
{
    /// <summary>Base URL of the Supabase project (no trailing slash).</summary>
    public const string Url = "https://qpuegsloagxefwadxsix.supabase.co";

    /// <summary>
    /// Supabase publishable (anon) key — safe to embed in distributed binaries.
    /// Corresponds to <c>SUPABASE_PUBLISHABLE_DEFAULT_KEY</c> in <c>.env</c>.
    /// </summary>
    public const string PublishableKey = "sb_publishable_nF9qmIfsyBc3tkPWeLBjqA_f79Y0Rze";

    /// <summary>PostgREST base URL for table-level REST calls, e.g. <c>RestBase + "/treatment_conditions"</c>.</summary>
    public static string RestBase => $"{Url}/rest/v1";
}
