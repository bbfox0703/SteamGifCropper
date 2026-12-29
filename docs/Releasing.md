# Releasing

## Steps

1. Merge the work into `main` and wait for the **Tests** workflow (`.github/workflows/tests.yml`, Windows) to pass.
2. Write the release notes (format below) before tagging.
3. Tag the commit on `main` and push the tag: `git tag vX.Y.Z` then `git push origin vX.Y.Z`.
   - New features or many behaviour changes: raise the minor number. Fixes only: raise the patch number.
   - Tag on `main` only; a tag elsewhere can pick the wrong previous version for the change list.
4. `.github/workflows/release.yml` runs the tests again, builds the self-contained zip
   (`SteamGifCropper-<tag>-win-x64-self-contained.zip`) and **publishes the release at once**, not as a draft.
   Nothing is published when a test fails.
5. The workflow fills the notes with the raw commit list. Replace that text with the prepared notes.
6. Check the release: the zip is attached, its size is close to the previous one, and it holds `SteamGifCropper.exe`
   and `gifsicle.exe` in the top folder.

`publish.cmd` is for local builds only: it needs an installed .NET runtime, the release zip does not.

## Release notes format

The style follows [UE5CEDumper](https://github.com/bbfox0703/UE5CEDumper/releases). English only. Sections in this
order; leave out one that has nothing to say:

1. One line saying what the program is, then "Self-contained Windows x64 build. No .NET runtime install required."
2. `## About this release` – one or two plain sentences ("A maintenance release: …", "A feature release: …").
3. `## New`
4. `## Fixed` – most serious first; ends with "Minor bug fixes." and "UI tweaks and fixes." when there are any.
5. `## Known issues` – only what users will run into.
6. `## After updating` – one-time steps, as `> ℹ️` or `> ⚠` notes.
7. `## Details` – the compare link, `https://github.com/bbfox0703/SteamGifCropper/compare/<previous>...<this>`.
8. `## Setup` – copy it from the last published release; it ends with the note about the unsigned exe.

## Release notes rules

- Write for people who only use the program: what changed for them, not how it works inside.
- One item is one sentence, two at most. No sub-bullets, measurements or commit hashes.
- Name each serious fix. Small ones share the line "Minor bug fixes.", small UI ones "UI tweaks and fixes."
- Leave out changes to documentation, tests, CI and refactoring.
- A bug that was introduced and fixed since the last release never reached users, so it is not a fix. When unsure,
  read the code at the old tag: `git show <previous tag>:<file>`.
- Say so when the previous release introduced the bug.
- Check every claim against the code, and do not pad the list.
- Put text with an `@` in a code span, or GitHub links it to someone's account.
