import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import test from "node:test";

import {
  assertVersionConsistency,
  inspectVersions,
  normalizeVersion,
  readProjectVersion,
  runCli,
  tagFor,
  updateProjectVersion,
} from "../release-version.mjs";

const PROJECT = `    <Version>1.0.0</Version>`;

test("normalizeVersion accepts stable and prerelease versions", () => {
  assert.equal(normalizeVersion("1.2.3"), "1.2.3");
  assert.equal(normalizeVersion("v1.2.3"), "1.2.3");
  assert.equal(normalizeVersion("1.2.3-beta.1"), "1.2.3-beta.1");
  assert.equal(tagFor("1.2.3"), "v1.2.3");
});

test("normalizeVersion rejects invalid versions", () => {
  assert.throws(() => normalizeVersion("1.2"), /x\.y\.z/);
  assert.throws(() => normalizeVersion("1.2.3+build"), /x\.y\.z/);
  assert.throws(() => normalizeVersion("1.2.3-beta.01"), /不能以 0 开头/);
});

test("readProjectVersion reads the single Version element", () => {
  assert.equal(readProjectVersion(PROJECT), "1.0.0");
});

test("updateProjectVersion replaces the version and keeps surrounding text", () => {
  const updated = updateProjectVersion(PROJECT, "2.3.4");
  assert.equal(updated, `    <Version>2.3.4</Version>`);
});

test("updateProjectVersion rejects missing or duplicate version elements", () => {
  assert.throws(() => updateProjectVersion("<Project />", "1.2.3"), /一个 <Version>/);
  assert.throws(
    () => updateProjectVersion("<Version>1.0.0</Version><Version>2.0.0</Version>", "1.2.3"),
    /找到 2 个/,
  );
});

test("assertVersionConsistency accepts matching version and rejects a mismatch", () => {
  const files = { appProject: "<Version>1.2.3</Version>" };
  assert.equal(assertVersionConsistency(files, "v1.2.3"), "1.2.3");
  assert.throws(() => assertVersionConsistency(files, "1.2.4"), /不一致/);
});

test("inspectVersions reports the project file and version", () => {
  const files = { appProject: "<Version>1.2.3</Version>" };
  assert.deepEqual(inspectVersions(files), [
    { file: "src/easyTodo.App/easyTodo.App.csproj", version: "1.2.3" },
  ]);
});

test("runCli updates, commits, and tags a temporary repository", () => {
  const repository = mkdtempSync(join(tmpdir(), "easyTodo-release-"));
  try {
    const projectDir = join(repository, "src", "easyTodo.App");
    mkdirSync(projectDir, { recursive: true });
    const projectFile = join(projectDir, "easyTodo.App.csproj");
    writeFileSync(projectFile, "<Project><Version>1.0.0</Version></Project>");

    const git = (args) => {
      const result = spawnSync("git", args, { cwd: repository, encoding: "utf8" });
      assert.equal(result.status, 0, result.stderr);
      return result.stdout.trim();
    };
    git(["init", "-q"]);
    git(["config", "user.name", "release test"]);
    git(["config", "user.email", "release@example.test"]);
    git(["add", "--", "src/easyTodo.App/easyTodo.App.csproj"]);
    git(["commit", "-q", "-m", "initial"]);

    runCli(["1.2.3", "--commit", "--tag"], repository);

    assert.equal(readProjectVersion(readFileSync(projectFile, "utf8")), "1.2.3");
    assert.equal(git(["log", "-1", "--format=%s"]), "chore(release): v1.2.3");
    assert.equal(git(["tag", "--list", "v1.2.3"]), "v1.2.3");
    assert.equal(git(["status", "--porcelain"]), "");
  } finally {
    rmSync(repository, { recursive: true, force: true });
  }
});

test("runCli refuses an unregistered project version file", () => {
  const repository = mkdtempSync(join(tmpdir(), "easyTodo-release-"));
  try {
    const projectDir = join(repository, "src", "extra");
    mkdirSync(projectDir, { recursive: true });
    writeFileSync(join(projectDir, "extra.csproj"), "<Project><Version>2.0.0</Version></Project>");

    assert.throws(() => runCli(["--check"], repository), /未登记的版本文件/);
  } finally {
    rmSync(repository, { recursive: true, force: true });
  }
});