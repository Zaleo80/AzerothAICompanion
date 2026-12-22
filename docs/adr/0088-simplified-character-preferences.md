# ADR 0088: Simplified character preferences

On 2026-12-07 the Product Owner replaced ADR 0087's mandatory seven-stage wizard with six stages:

1. Describe: one editable description. Consolidate legacy answers without truncation. The detailed
   example is optional inspiration activated by Use and edit example, never initial player data.
2. Analyse: automatically interpret explicit goals and complementary ideas in one existing private
   setup request, showing an indeterminate progress indicator. No separate identification/suggestion
   buttons, type controls, scope controls or inclusion checkboxes. No requests on opening Preferences.
3. Your goals: include candidates initially; allow removal and manual addition. Keep types/provenance
   internally and apply only to the selected character. Failure offers explicit retry or manual entry;
   cancellation/late results cannot save anything. Firm limits remain constraints, independent of weights.
4. Balance: distribute exactly 100% across retained goals, preserving existing locks and weights.
5. Your companion: combine behaviour and adaptive intelligence; default new setups to Proactive and
   Automatic. Preserve existing explicit choices, including weights adjusted by bounded adaptation.
6. Done: concise review, with the sole final save action. Preserve original profile history and notes.

The Character menu has only the current-character selector, Preferences (this wizard with the current
profile), and Advanced settings. The advanced dialog opens Character limits, Gameplay profile, Objectives
and Player memory. Rename Assistant to ChatGPT and move Settings / Sign in into it. Help contains only
About and Debug. This supersedes ADR 0087's presentation and per-candidate confirmation requirements;
final Done still confirms the complete character-only draft. Model tools remain bounded and private.
No fixed gameplay interpretation branches or additional provider requests are introduced.
