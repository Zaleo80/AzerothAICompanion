# Portable release public references

`bundle.zip` contains only validated public navigation/reference generations and bounded
HTTP revision receipts tied to their source hashes. `manifest.json` pins every member, the
complete archive, the target client key, application release and preparation time. Preparation
time is packaging metadata; original source retrieval/publication dates and source builds are
retained inside each generation. Unknown publisher builds remain unknown.

Prepared by `scripts/Prepare-PublicReferenceBundle.ps1` through the application's existing
bounded public-data updaters. The checked-in bundle is required by normal builds and includes
all seven supported components. Tests and the published smoke check require no downloads.
Release preparation must run again for each new application version; normal build verification
is offline. No player settings, characters, private research or authentication data are included.

Each artwork, atlas, flight and fishing generation includes `sources.zip` with original source
snapshots and attribution. The navigation generation includes the upstream GPL source archive,
licence/third-party notices and client-table snapshots. See the repository's third-party notices;
no additional redistribution licence, publisher build or current gameplay verification is implied.
