# A small pilot for AI-assisted migration

A developer could ask a local agent to find the first change worth reviewing in an MVC 5 application. NetLift already supplies the analysis and previews. The agent can connect a warning to the relevant code and suggest a regression test. The developer decides which behavior must survive.

The [optional NetLift skill](../skills/netlift-migration/SKILL.md) contains the commands. Give the file to an agent for this task or use it as a checklist. No global installation, model provider or MCP server is needed. NetLift runs locally. Check where the agent itself processes input before sharing any source or output.

## Try it on one application

Use a fresh scratch directory outside both repositories. Copy `tests/fixtures/mvc5-basic` into `sample/` and place a trusted, already published NetLift CLI, including its dependencies, in `cli/`. Use the version containing the preview fixes in this branch. Leave `report/` for the CLI to create. Try this request.

> Review sample/Mvc5Basic.sln for net11.0. Preview only. Identify one dependency that needs manual work, propose a behavior test and tell me what would block applying this change.

1. **Inspect.** Check that the JSON covers the one expected project. The sample flags `Microsoft.AspNet.Mvc`. The migration preview also lists legacy authentication packages for manual review. A successful command can still report migration blockers.
2. **Choose a test.** On an application that uses cookie sign-in, choose a protected route. Record what happens anonymously, after sign-in and after sign-out. Compare the redirect destination and access to protected content before and after the migration. If the fixture lacks that flow, report the gap. A package reference alone cannot establish behavior.
3. **Review a change.** With approval, apply to a second disposable copy and inspect the whole diff, including new files and deletions. Stop if files outside the agreed scope change, a project is missing or a behavior check fails. Keep any CQRS refactoring separate.
4. **Decide on release.** Review the build, tests, remaining manual work and rollback plan with the application owner. Applying a migration to a copy grants no authority to deploy it.

## A possible read-only MCP adapter

If several tools need this workflow, start with one local operation, `analyze(solutionId, target)`. This is a proposal. There is no MCP server to configure today.

Map an approved ID to a fixed workspace. Check resolved project paths, including links, before invoking the trusted CLI with fixed arguments and an isolated report directory. Return only the target, analyzed project count, issue counts by severity and a flag for incomplete coverage. Keep raw paths, diagnostics, source and configuration local. Expose no shell, build, migration or release operation.

Test a complete fixture against the CLI report. Also check a missing project, a linked path outside the allowed tree, an unsupported target, a timeout and malformed stdout. Reject invalid input before invocation. Never present incomplete coverage as a clean analysis. Verify that the source tree is unchanged and that responses contain no absolute paths or secrets.
