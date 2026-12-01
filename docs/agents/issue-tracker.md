# GitHub issue tracker

Use GitHub Issues in `Gvxng/AzureFinalProject` for specs and implementation tickets. Check the target with `gh repo view --json nameWithOwner` and pass `--repo Gvxng/AzureFinalProject` for issue writes.

## Issue operations

- Create an issue with `gh issue create --title "<title>" --body-file "<file>"`. For a multiline issue body or comment, write the exact text to a temporary file.
- Read an issue with `gh issue view <number> --json number,title,body,labels,comments`.
- List issues with `gh issue list --json number,title,body,labels,comments`, adding the applicable `--state` and `--label` filters.
- Comment with `gh issue comment <number> --body-file "<file>"`. For closure, post the explanation, then run `gh issue close <number>`.
- Update labels with `gh issue edit <number> --add-label "<label>"` or `--remove-label "<label>"`. Read the [triage label mapping](triage-labels.md) for the configured vocabulary.

When a skill says to publish to the issue tracker, create a GitHub issue. When it says to fetch the relevant ticket, read the referenced GitHub issue.

## Sub-issues and dependencies

Use GitHub sub-issues and issue dependencies when one ticket belongs to or depends on another. On a CLI that supports them, use `gh issue edit <parent> --add-sub-issue <child>` and `gh issue edit <child> --add-blocked-by <blocker>`.

For older versions of `gh`, get the related issue's numeric database ID with `gh api repos/Gvxng/AzureFinalProject/issues/<number> --jq .id`. Link a child with `gh api --method POST repos/Gvxng/AzureFinalProject/issues/<parent>/sub_issues -F sub_issue_id=<child-id>`. Add a blocker with `gh api --method POST repos/Gvxng/AzureFinalProject/issues/<child>/dependencies/blocked_by -F issue_id=<blocker-id>`. If those relationships are unavailable, put `Part of #<parent>` or `Blocked by: #<number>` at the top of the child issue body.

To count open blockers, read `.issue_dependencies_summary.blocked_by` from `gh api repos/Gvxng/AzureFinalProject/issues/<number>`. Work becomes startable after all blockers close.

## Pull requests as a triage surface

**PRs as a request surface: no.**

## Wayfinding operations

- Create one map issue with the `wayfinder:map` label and record Notes, Decisions-so-far, and Fog in its body.
- Create child issues with `wayfinder:<type>` labels such as `wayfinder:task` and link them to the map. Use native dependencies to record blockers.
- Pick the first open, unassigned, unblocked child in map order. Claim it with `gh issue edit <number> --add-assignee "@me"`.
- Resolve a child by commenting with the result, closing it, and adding the decision and link to the map.
