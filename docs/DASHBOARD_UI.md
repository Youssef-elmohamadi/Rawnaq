# Dashboard management pages

Use the merchant or administration layout already selected for the page. The shell supplies breadcrumbs, language, direction, theme and workspace navigation. Keep page titles, creation actions and contextual descriptions in the page body.

Project breadcrumbs use the authorized workspace, store and project. The Projects link opens the list for the active store when one is present. Product review and product details appear as ancestors of the applicable product and image pages. Only the current location has `aria-current="page"`.

Incomplete projects show Resume project and the next step on cards, table rows and the project overview. The resume link rechecks access and reads the current saved step when opened. A review with zero remaining products and images returns to Upload files. Read-only and archived projects open the overview.

Project import keeps each step focused on its main action. Merchant-facing guidance uses spreadsheet columns, product details and photos. File replacement, technical limits and optional brand and product settings use disclosures. Product review surfaces the next issue that blocks confirmation.

## Record lists

Render `Dashboard/_RecordList` with a `DashboardList`. Supply a stable list ID, localized title and column keys, a Razor rows partial, the page data, the authorized row count and the empty message. Each row starts with a row header. Keep row actions in the last cell. Sessions, staff and audit pages use this pattern. Merchant workspace cards and the compact team directory follow the workspace-specific interactions below.

- Opt into sorting by column index. Use an ISO `time[datetime]` for sortable dates and render a localized timestamp alongside its time zone.
- Mark category or status values with `data-facet`. For a second staff-role filter, mark each authorized role with `data-role-facet`. Supply an invariant UTC `data-date="yyyy-MM-dd"` on rows for date filtering.
- Search, filters, totals and page sizes operate on the records returned by the existing query. Staff uses batches of 30, platform audit returns the latest 100 events and team activity the latest 50. Use a scope note for capped lists. For larger future modules use their own authorized query and paging contract.
- Projects default to workspace cards with a table view. Both views and product review use server-side search, filtering and pagination. View changes retain the list controls in the workspace route.
- Keep ordinary search text, sort order and paging in the tab. Back navigation uses browser history. A short-lived same-tab handoff carries list controls across edit redirects. Never use this state for authorization or store field values, credentials or codes in it.
- Render the real empty state on the server. Keep a permitted creation action accessible when the list is empty. The filter panel provides a separate no-match message and reset. Without JavaScript the delivered records remain readable.
- Use a semantic table, localized badges and `record-details` disclosures. Supply label/value pairs for details. The narrow layout keeps values and actions together per record. Use localized control labels in both resource files.

## Editing and sensitive actions

Use `Dashboard/_PageHeader`, `records-grid` for paired fields and `Dashboard/_FormActions` for ordinary save/discard forms. The discard control resets the form to its rendered values. Mark ordinary profile or workspace forms with `data-watch-edits` for the unsaved-changes prompt. Keep credential and verification forms out of draft handling. Use a dedicated section for complex changes and keep the current list in place for short edits.

Render authorized actions inside each row. Preserve the original handler, POST fields, antiforgery token, tenant route, culture and recent-verification checks. Staff role changes and overrides use the existing access form. Keep deletion, suspension, revocation and invitation cancellation explicit.

The shared confirmation dialog accepts a localized consequence in `data-confirm`, an optional display name in `data-record`, and `data-danger` for destructive actions. Put attributes on the submit button when a form has multiple actions. Leave submitter names, values and alternate handlers intact. Use the existing localized validation, feedback and button loading components.

## Owner review

Check the merchant and staff paths on desktop and mobile, Arabic and English, and the three themes. Include an empty list, filtered results, paging, edit and return, invalid input, cancelling a confirmation with Escape, and recently verified versus restricted access.

## Merchant workspaces

The six owner-approved workspace references govern the directory and switcher, creation, settings, team roster, permission editor and confirmation dialogs. Render cards from active memberships. Preserve workspace and language in links. A single workspace opens directly after sign-in unless a permitted return destination takes precedence. The member count is shown with team-view access. Workspace cards link to the current available wallet balance when the member has balance access.

Creation uses the signed-in, confirmed merchant identity with an active membership and no personal deletion request. The account, Owner membership, zero-credit wallet and audit event commit together. Reposting the same creation form reuses its result. The operation leaves the current identity and its trial usage in place. Legacy unnamed workspaces have a localized label; their owner must name them before requesting deletion.

A recipient can open the original invitation email or paste its link into the selected pending invitation. The server requires the original single-use token and matching signed-in identity. Declining closes the invitation and withdraws queued delivery. Invitations carry a role; invitation-level grants and editing a pending role are unsupported. The Owner may delegate the supported financial grants after acceptance. Ownership transfer remains unavailable pending its own workflow. Deletion requires the exact saved name, password and any required MFA. The displayed deadline is the end of cancellation, not an automatic purge date.

Owner acceptance is pending. Review in both languages and themes, including small screens, keyboard dialogs, retained inputs after rejection, cross-tab switching, stale invitations, role changes and deletion cancellation. Existing browser fixtures using the previous table, inline editor and deletion forms require the new navigation and confirmation steps.

## Layout & billing UI updates

- `Account/Billing/_ViewStart.cshtml` and `Admin/_ViewStart.cshtml` enforce strict dashboard shell boundaries so authenticated merchant billing and staff modules never fall back to `_AuthenticationLayout`.
- `_Layout.cshtml` loads `workspaces.css`, `billing.css`, and `workspaces.js` across both merchant and administration shells, plus `projects.css` for admin AI/project previews.
- Wallet & Billing (`wwwroot/css/billing.css`, `_BillingLedger.cshtml`) uses a gradient available-balance hero card, trial progress meters (3 products / 9 images), 5-metric breakdown strip, icon tabs, semantic status badges, and LTR-isolated `before → after` balance deltas (`.billing-delta`).
- `dashboard.css` and `billing.css` apply dark-mode active-tab/popover icon filters for both `[data-theme="dark"]` and `[data-theme="system"]` under `prefers-color-scheme: dark`.
