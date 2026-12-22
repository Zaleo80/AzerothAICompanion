# ADR 0017: Provider sharing without a separate toggle

## Decision

The Product Owner explicitly requested removal of the provider-sharing setting. Questions, saved goals and selected character context may be sent to the selected provider for AI requests without a separate sharing toggle. This supersedes the sharing-consent toggle described in earlier ADRs.

Remove AllowContextSharing from settings, its checkbox and the manual/automatic/provider request guards. Existing JSON files may contain either value of allowContextSharing; both are ignored and the field is omitted on the next save. Connection diagnostics report sharing as enabled. Settings explains what AI requests send.

## Boundaries

Provider selection, subscription OAuth, helper-owned token storage and explicit API billing acknowledgement remain unchanged. Automatic advice remains a separate opt-in with existing batching, cooldown and freshness requirements. Visual capture, visual context import and addon installation retain their separate authorization. Existing values for those settings are preserved.

Imports alone, coordinates and local map/display updates never trigger inference. Removing the sharing setting does not start a provider request on settings load or save. Authenticated live research continues to require an observed search completion and citations.

## Validation

Regression coverage loads legacy sharing values, verifies that saving removes the retired field, and keeps automatic advice and visual defaults disabled. Fake-provider tests exercise manual general-chat and character-context requests with legacy sharing disabled, and the selected subscription advisor without sharing configuration. Existing OAuth button tests continue to use fake RPC/browser handlers. No real credentials or paid API requests are used.
