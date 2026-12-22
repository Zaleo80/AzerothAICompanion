# ADR 0059: Remove the manual character spending limit

## Decision

On 2026-12-03 the Product Owner asked to remove the spending-limit setting everywhere after
seeing the onboarding checkbox and gold amount. Remove that control, its review line and the
equivalent Character → Preferences row. Retire CharacterPreferences.SpendingLimitCopper entirely;
older JSON values are ignored and omitted when preferences are serialized again. Preserve the
other hard settings, original playstyle writing, goals, histories, observations and consent.

The provider travel projection exposes dated observed MoneyCopper without the redundant
SpendingCeilingCopper field. Both native and sourced-graph local routing use that balance minus
the existing shared, justified reserve. Remove instructions that ask providers to honor a manual
cap. Shared expenses still account for upcoming relevant repairs, supplies, training and travel;
never treat future income as carried funds or assume missing costs are zero. Missing/stale money
remains unknown, known zero remains zero, known flight quotes enforce the cumulative available
budget, and missing flight fares retain the ADR 0056 unknown-total behavior.

This supersedes only the manual-cap portions of ADRs 0009, 0016 and 0020–0024. Their observation,
evidence, timing, eligibility, research, consent and local routing boundaries continue to apply.
Natural-language goals remain player context; removing the setting does not rewrite user prose.
The change creates no new provider-request trigger and does not update the addon.

## Verification

Test that legacy null, zero, positive and negative cap values are ignored, disappear from provider
and saved preference JSON, and cannot reduce observed available funds. Preserve existing tests
for insufficient/unknown money, cumulative route costs, shared reserves and unknown fares. Verify
that both preference surfaces and the wizard review omit the retired control while retaining
the other settings and exact written answers. Build/test Release using isolated output while the
current wizard is open, then stage and smoke-test the portable executable before replacing the
closed executable. Preserve any open onboarding draft across the deployment.
