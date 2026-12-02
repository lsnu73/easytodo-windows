import assert from "node:assert/strict";
import test from "node:test";

import {
  buildPackArgs,
  buildPublishArgs,
  normalizeRepositoryUrl,
  PROJECT_FILE,
} from "../package-windows.mjs";

test("normalizeRepositoryUrl converts common Git remote formats", () => {
  assert.equal(
    normalizeRepositoryUrl("git@github.com:owner/repo.git"),
    "https://github.com/owner/repo",
  );
  assert.equal(
    normalizeRepositoryUrl("ssh://git@github.com/owner/repo.git"),
    "https://github.com/owner/repo",
  );
  assert.equal(
    normalizeRepositoryUrl("https://github.com/owner/repo.git"),
    "https://github.com/owner/repo",
  );
  assert.equal(normalizeRepositoryUrl("http://github.com/owner/repo/"), "https://github.com/owner/repo");
  assert.equal(normalizeRepositoryUrl(""), "");
});

test("buildPublishArgs uses the project version and output directory", () => {
  const args = buildPublishArgs("1.2.3", "https://github.com/owner/repo", ".artifacts/publish");

  assert.ok(args.includes(PROJECT_FILE));
  assert.ok(args.includes("-c"));
  assert.ok(args.includes("Release"));
  assert.ok(args.includes("win-x64"));
  assert.ok(args.includes("--self-contained"));
  assert.ok(args.includes("-p:Version=1.2.3"));
  assert.ok(args.includes("-p:RepositoryUrl=https://github.com/owner/repo"));
  assert.deepEqual(args.slice(-2), ["-o", ".artifacts/publish"]);
});

test("buildPublishArgs omits an empty repository URL", () => {
  const args = buildPublishArgs("1.2.3", "", ".artifacts/publish");

  assert.ok(!args.some((arg) => arg.startsWith("-p:RepositoryUrl=")));
});

test("buildPackArgs keeps installer identity and icon", () => {
  const args = buildPackArgs("1.2.3", ".artifacts/publish", ".artifacts/releases");

  assert.deepEqual(args.slice(0, 4), ["pack", "--packId", "easyTodo", "--packVersion"]);
  assert.ok(args.includes("1.2.3"));
  assert.ok(args.includes("--packDir"));
  assert.ok(args.includes("--outputDir"));
  assert.ok(args.includes("--mainExe"));
  assert.ok(args.includes("easyTodo.App.exe"));
  assert.ok(args.includes("--icon"));
  assert.ok(args.includes("src/easyTodo.App/Assets/app.ico"));
});