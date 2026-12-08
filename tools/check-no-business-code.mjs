#!/usr/bin/env node
// ---------------------------------------------------------------------------
// mySetu Dynamic Form Engine - "no business code" check
//
// The product's one acceptance criterion is that a new module, form, table, rule
// set and approval workflow need no Angular or .NET change. This file checks the
// mechanical half of that claim: that the ENGINE's source never names a business
// module or form.
//
// It collects every module and form code that exists only as configuration - the
// EHS seed and the Phase 9 acceptance definitions - and looks for them in
// backend/src and frontend/src, comments removed. A hit means somebody has written
// "if the form is the incident report..." into the engine, which is exactly the
// thing the architecture forbids.
//
//   node tools/check-no-business-code.mjs
//
// Exit code 0 when clean, 1 when anything is found. Zero dependencies.
// ---------------------------------------------------------------------------

import { readFile, readdir, stat } from 'node:fs/promises';
import { dirname, extname, join, relative, sep } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const HERE = dirname(fileURLToPath(import.meta.url));
const REPO = join(HERE, '..');

/** Class names the original specification named as things that must never exist. */
const FORBIDDEN_CLASS =
  /\b\w*(SafetyTraining|Accident|VehicleInspection|IncidentReport|WorkPermit|TrainingRequest)\w*(Component|Controller|Service|Page|Module|Repository)\b/;

/**
 * Every code that is configuration. Module and form codes only: master-list codes
 * are left out on purpose, because "DEPARTMENT" would match the Department
 * property every user has, and that is an attribute of a person, not a module.
 */
export async function businessCodes(repo = REPO) {
  const codes = new Set();

  const modules = JSON.parse(await readFile(join(repo, 'tools', 'seed', 'data', 'modules.json'), 'utf8'));

  for (const module of modules) {
    codes.add(module.code);

    for (const fileName of module.forms ?? []) {
      const form = JSON.parse(
        await readFile(join(repo, 'tools', 'seed', 'data', 'forms', fileName), 'utf8'));
      codes.add(form.code);
    }
  }

  const definitions = join(repo, 'tools', 'acceptance', 'definitions');

  for (const fileName of await readdir(definitions).catch(() => [])) {
    if (!fileName.endsWith('.json')) continue;

    const doc = JSON.parse(await readFile(join(definitions, fileName), 'utf8'));
    if (doc.module?.code) codes.add(doc.module.code);
    if (doc.form?.code) codes.add(doc.form.code);
    if (doc.workflow?.code) codes.add(doc.workflow.code);
  }

  return [...codes].sort();
}

/**
 * The spellings a code could appear in. A single-word code ("PERMIT") is only
 * looked for in capitals — "Permit" and "permit" are ordinary words the engine is
 * allowed to use. A multi-word code is looked for in every casing, because
 * "VehicleInspection" in a class name is exactly what this check exists to catch.
 */
export function spellings(code) {
  const words = code.toLowerCase().split('_').filter(Boolean);
  const out = new Set([code]);

  if (words.length > 1) {
    const pascal = words.map((w) => w[0].toUpperCase() + w.slice(1)).join('');
    out.add(pascal);
    out.add(pascal[0].toLowerCase() + pascal.slice(1));
    out.add(words.join('-'));
  }

  return [...out];
}

function stripComments(text, extension) {
  if (extension === '.html') {
    return text.replace(/<!--[\s\S]*?-->/g, (match) => match.replace(/[^\n]/g, ' '));
  }

  // Block comments first, keeping their newlines so line numbers stay right.
  return text
    .replace(/\/\*[\s\S]*?\*\//g, (match) => match.replace(/[^\n]/g, ' '))
    .replace(/(^|[^:"'])\/\/.*$/gm, '$1');
}

async function* sourceFiles(directory) {
  let entries;

  try {
    entries = await readdir(directory, { withFileTypes: true });
  } catch {
    return;
  }

  for (const entry of entries) {
    const path = join(directory, entry.name);

    if (entry.isDirectory()) {
      if (['bin', 'obj', 'node_modules', 'dist', 'assets', '.angular', 'Migrations'].includes(entry.name)) {
        continue;
      }

      yield* sourceFiles(path);
    } else if (['.cs', '.ts', '.html', '.scss'].includes(extname(entry.name))) {
      yield path;
    }
  }
}

/**
 * Scans the engine's source. Returns the hits; an empty array is a pass.
 * Used by this file on its own and by the acceptance runner at the end of a run.
 */
export async function scan({ repo = REPO, codes } = {}) {
  const list = codes ?? (await businessCodes(repo));

  const patterns = list.flatMap((code) =>
    spellings(code).map((spelling) => ({
      code,
      spelling,
      regex: new RegExp(`(?<![A-Za-z0-9_-])${spelling.replace(/[-]/g, '\\-')}(?![A-Za-z0-9_-])`),
    })));

  const hits = [];
  const roots = [join(repo, 'backend', 'src'), join(repo, 'frontend', 'src')];
  let files = 0;

  for (const root of roots) {
    for await (const file of sourceFiles(root)) {
      files++;

      const text = stripComments(await readFile(file, 'utf8'), extname(file));
      const lines = text.split('\n');

      lines.forEach((line, index) => {
        for (const pattern of patterns) {
          if (pattern.regex.test(line)) {
            hits.push({ file: relative(repo, file).split(sep).join('/'), line: index + 1,
                        found: pattern.spelling, code: pattern.code });
          }
        }

        const forbidden = FORBIDDEN_CLASS.exec(line);
        if (forbidden) {
          hits.push({ file: relative(repo, file).split(sep).join('/'), line: index + 1,
                      found: forbidden[0], code: '(named in the specification as forbidden)' });
        }
      });
    }
  }

  return { hits, files, codes: list };
}

// ---------------------------------------------------------------- stand-alone

const invokedDirectly = import.meta.url === pathToFileURL(process.argv[1] ?? '').href;

if (invokedDirectly) {
  const exists = await stat(join(REPO, 'backend', 'src')).then(() => true, () => false);

  if (!exists) {
    console.error('\n  Run this from inside the project: backend/src was not found.\n');
    process.exit(2);
  }

  const { hits, files, codes } = await scan();

  console.log(`\n  Checked ${files} source files for ${codes.length} business codes:`);
  console.log(`  ${codes.join(', ')}\n`);

  if (hits.length === 0) {
    console.log('  OK  the engine names no business module or form.\n');
    process.exit(0);
  }

  for (const hit of hits) {
    console.log(`  FOUND  ${hit.file}:${hit.line}  "${hit.found}"  (${hit.code})`);
  }

  console.log(`\n  ${hits.length} place(s) where the engine names a business module or form.\n`);
  process.exit(1);
}
