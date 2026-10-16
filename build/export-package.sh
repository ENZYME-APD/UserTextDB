#!/usr/bin/env bash
# Commits the .yak built in dist/ to the 'packages' branch, so every released package is
# archived in git (and can be copied to the public repo's release/ folder).
set -euo pipefail
version=$(grep '^version:' RhinoUserTextDatabase/manifest.yml | awk '{print $2}')
tmp=$(mktemp -d)
cp dist/*.yak "$tmp/"

git config user.name "github-actions[bot]"
git config user.email "41898282+github-actions[bot]@users.noreply.github.com"
if git fetch --depth=1 origin packages 2>/dev/null; then
  git checkout -q -B packages FETCH_HEAD
else
  git checkout -q --orphan packages
  git rm -rq --cached . || true
fi
cp "$tmp"/*.yak .
git add -f ./*.yak
git commit -q -m "Package $version (built from ${GITHUB_SHA:-local})" || echo "Package $version already archived"
git push -q origin packages
echo "::notice title=Archived package::$(ls "$tmp")"
