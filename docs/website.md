# Website

The [public website](https://azerothaicompanion.com/) lives in [website/](../website/).
Edit the site here and reuse gallery images from [assets/](../website/assets/) in the
[project README](../README.md). Keep credentials, deployment profiles and local
configuration outside this directory. Everything in it goes to the public web root.

## Preview and review

Open `website/index.html` for a static preview. For the optional public sponsor goal,
use PHP 8 with cURL and run `php -S 127.0.0.1:8080 -t website` from the repository root.
Open http://127.0.0.1:8080/ and check navigation, the gallery and the community links.
The progress bar stays hidden if the public goal is unavailable.

Review every screenshot for private information and run
`./scripts/Test-PublicationPrivacy.ps1 -Path website` before pushing.
Submit changes to Develop. The [deployment workflow](../.github/workflows/website.yml)
runs when a push to main changes files under `website/`. Pull requests do not deploy.
To retry after setup, run **Deploy website** from Actions on main.

## One-time Azure setup

1. Create a dedicated Microsoft Entra application and service principal for the
   website following the [App Service OIDC guide](https://learn.microsoft.com/en-us/azure/app-service/deploy-github-actions).
   Assign **Website Contributor** to the principal at the target App Service resource
   scope only. Use the existing PHP web app that serves the domain.
2. Get the exact main branch subject from GitHub with an administrator's CLI session.
   This repository uses [immutable OIDC subjects](https://docs.github.com/en/actions/reference/security/oidc).
   A subject made from the repository name alone will fail.

   ```powershell
   $prefix = gh api repos/Zaleo80/AzerothAICompanion/actions/oidc/customization/sub --jq .sub_claim_prefix
   if (!$prefix -or $prefix -eq 'null') { throw 'Check the repository OIDC settings.' }
   "${prefix}:ref:refs/heads/main"
   ```

3. In the app registration add a federated credential using **Other issuer**.
   Use issuer `https://token.actions.githubusercontent.com`, the exact subject printed
   above and audience `api://AzureADTokenExchange`. Keep main protected and review
   workflow changes. This trust applies to jobs with OIDC permission on main.
4. Under **Settings → Secrets and variables → Actions**, add repository secrets
   `AZURE_CLIENT_ID` (application ID), `AZURE_TENANT_ID` and `AZURE_SUBSCRIPTION_ID`.
   Add the repository variable `AZURE_WEBAPP_NAME` with the App Service resource name.
   No personal access token, client secret or publish profile is required.
5. After deployment, verify the live gallery, GitHub links and sponsor endpoint.
   To roll back, revert the website change through Develop and promote the revert to main.
