import { spawnSync } from "node:child_process";
import { readFileSync, readdirSync, writeFileSync } from "node:fs";
import { dirname, relative, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const root = resolve(dirname(fileURLToPath(import.meta.url)), "..");

export const VERSION_FILES = {
  appProject: "src/easyTodo.App/easyTodo.App.csproj",
};

const VERSION_PATTERN =
  /^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?$/;
const VERSION_ELEMENT = /<Version>\s*([^<]+?)\s*<\/Version>/g;

export function normalizeVersion(value) {
  let version = value.trim();
  if (version.startsWith("v") || version.startsWith("V")) version = version.slice(1);
  const match = VERSION_PATTERN.exec(version);
  if (match === null) {
    throw new Error(`版本号必须是 x.y.z 或 x.y.z-预发布标识，收到：${value}`);
  }
  const prerelease = match[4];
  if (prerelease) {
    for (const identifier of prerelease.split(".")) {
      if (/^\d+$/.test(identifier) && identifier.length > 1 && identifier.startsWith("0")) {
        throw new Error(`预发布数字标识不能以 0 开头，收到：${value}`);
      }
    }
  }
  return version;
}

export function tagFor(version) {
  return `v${normalizeVersion(version)}`;
}

export function readProjectVersion(text) {
  const matches = [...text.matchAll(VERSION_ELEMENT)];
  if (matches.length !== 1) {
    throw new Error(`项目文件必须且只能包含一个 <Version>，实际找到 ${matches.length} 个`);
  }
  return normalizeVersion(matches[0][1]);
}

export function updateProjectVersion(text, version) {
  const normalized = normalizeVersion(version);
  const matches = [...text.matchAll(VERSION_ELEMENT)];
  if (matches.length !== 1) {
    throw new Error(`项目文件必须且只能包含一个 <Version>，实际找到 ${matches.length} 个`);
  }
  return text.replace(VERSION_ELEMENT, `<Version>${normalized}</Version>`);
}

export function readVersionFiles(repositoryRoot = root) {
  return Object.fromEntries(
    Object.entries(VERSION_FILES).map(([key, file]) => [
      key,
      readFileSync(resolve(repositoryRoot, file), "utf8"),
    ]),
  );
}

function findVersionProjectFiles(repositoryRoot) {
  const files = [];
  const walk = (directory) => {
    for (const entry of readdirSync(directory, { withFileTypes: true })) {
      if (entry.name === "bin" || entry.name === "obj" || entry.name === ".git") continue;
      const path = resolve(directory, entry.name);
      if (entry.isDirectory()) walk(path);
      else if (entry.name.endsWith(".csproj") && /<Version>\s*[^<]+<\/Version>/.test(readFileSync(path, "utf8"))) {
        files.push(relative(repositoryRoot, path).replaceAll("\\", "/"));
      }
    }
  };
  const sourceRoot = resolve(repositoryRoot, "src");
  try {
    walk(sourceRoot);
  } catch (error) {
    if (error.code !== "ENOENT") throw error;
  }
  return files;
}

export function assertRegisteredVersionFiles(repositoryRoot) {
  const registered = new Set(Object.values(VERSION_FILES));
  const unexpected = findVersionProjectFiles(repositoryRoot).filter((file) => !registered.has(file));
  if (unexpected.length > 0) {
    throw new Error(`发现未登记的版本文件，请加入 VERSION_FILES：\n${unexpected.join("\n")}`);
  }
}

export function inspectVersions(files) {
  return Object.entries(VERSION_FILES).map(([key, file]) => ({
    file,
    version: readProjectVersion(files[key]),
  }));
}

export function assertVersionConsistency(files, expectedVersion) {
  const entries = inspectVersions(files);
  const versions = [...new Set(entries.map((entry) => entry.version))];
  if (versions.length !== 1) {
    const details = entries.map((entry) => `${entry.file}: ${entry.version}`).join("\n");
    throw new Error(`版本不一致：\n${details}`);
  }

  const version = versions[0];
  if (expectedVersion) {
    const expected = normalizeVersion(expectedVersion);
    if (version !== expected) {
      throw new Error(`版本 ${version} 与期望值 ${expected} 不一致`);
    }
  }
  return version;
}

export function updateVersions(files, version) {
  const normalized = normalizeVersion(version);
  const updated = Object.fromEntries(
    Object.entries(files).map(([key, text]) => [key, updateProjectVersion(text, normalized)]),
  );
  assertVersionConsistency(updated, normalized);
  return updated;
}

function parseArgs(args) {
  const options = { check: false, commit: false, tag: false, positional: [] };
  for (const arg of args) {
    if (arg === "--check") options.check = true;
    else if (arg === "--commit") options.commit = true;
    else if (arg === "--tag") options.tag = true;
    else if (arg.startsWith("--")) throw new Error(`未知参数：${arg}`);
    else options.positional.push(arg);
  }
  if (options.tag && !options.commit) {
    throw new Error("--tag 必须与 --commit 一起使用");
  }
  if (options.check && (options.commit || options.tag)) {
    throw new Error("--check 不能与 --commit 或 --tag 同时使用");
  }
  if (options.check && options.positional.length > 1) {
    throw new Error("用法：release-version.mjs --check [x.y.z]");
  }
  if (!options.check && options.positional.length !== 1) {
    throw new Error("用法：release-version.mjs <x.y.z> [--commit] [--tag]");
  }
  return options;
}

function runGit(repositoryRoot, args, allowedStatuses = [0]) {
  const result = spawnSync("git", args, {
    cwd: repositoryRoot,
    encoding: "utf8",
    stdio: ["ignore", "pipe", "pipe"],
  });
  if (result.error) throw new Error(`无法执行 git：${result.error.message}`);
  if (!allowedStatuses.includes(result.status)) {
    const detail = result.stderr.trim() || result.stdout.trim();
    throw new Error(`git ${args.join(" ")} 失败${detail ? `：\n${detail}` : ""}`);
  }
  return result;
}

function prepareGitRelease(repositoryRoot, version, tag) {
  if (runGit(repositoryRoot, ["status", "--porcelain"]).stdout.trim()) {
    throw new Error("创建发布提交前，工作区必须干净");
  }
  if (tag) {
    for (const tagName of [`v${version}`, `V${version}`, version]) {
      const existing = runGit(
        repositoryRoot,
        ["show-ref", "--verify", "--quiet", `refs/tags/${tagName}`],
        [0, 1],
      );
      if (existing.status === 0) throw new Error(`Tag ${tagName} 已存在`);
    }
  }
}

function commitAndTag(repositoryRoot, version, tag) {
  const files = Object.values(VERSION_FILES);
  runGit(repositoryRoot, ["add", "--", ...files]);
  runGit(repositoryRoot, ["commit", "-m", `chore(release): v${version}`, "--", ...files]);
  if (tag) runGit(repositoryRoot, ["tag", `v${version}`]);
}

export function runCli(args, repositoryRoot = root) {
  const options = parseArgs(args);
  assertRegisteredVersionFiles(repositoryRoot);
  const files = readVersionFiles(repositoryRoot);

  if (options.check) {
    const version = assertVersionConsistency(files, options.positional[0]);
    const expected = options.positional[0] ? `，与期望值一致` : "";
    console.log(`版本 ${version} 一致${expected}`);
    return;
  }

  const version = normalizeVersion(options.positional[0]);
  const updated = updateVersions(files, version);
  const changed = Object.keys(VERSION_FILES).filter((key) => updated[key] !== files[key]);
  if (changed.length === 0 && (options.commit || options.tag)) {
    throw new Error(`版本已经是 ${version}，没有创建发布提交`);
  }
  if (options.commit) prepareGitRelease(repositoryRoot, version, options.tag);

  for (const key of changed) {
    writeFileSync(resolve(repositoryRoot, VERSION_FILES[key]), updated[key], "utf8");
  }
  assertVersionConsistency(readVersionFiles(repositoryRoot), version);

  if (options.commit) commitAndTag(repositoryRoot, version, options.tag);

  if (changed.length === 0) console.log(`版本已经是 ${version}`);
  else console.log(`已更新 ${changed.length} 个版本文件到 ${version}`);
  if (options.commit) console.log(`已创建提交 chore(release): v${version}`);
  if (options.tag) console.log(`已创建 Tag v${version}`);
}

const isMain = process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url);
if (isMain) {
  try {
    runCli(process.argv.slice(2));
  } catch (error) {
    process.stderr.write(`${error.message}\n`);
    process.exitCode = 1;
  }
}