#!/usr/bin/env node
// ---------------------------------------------------------------------------
// mySetu Dynamic Form Engine - EHS reference data seeder
//
// Loads a realistic EHS configuration into a running instance: master lists,
// users with multiple roles, modules, and six published forms complete with
// formulas and rules.
//
// It drives the PUBLIC HTTP API, not the database. That is the point:
//
//   * every row it creates goes through the same validation an admin's clicks
//     would, so nothing lands in the database that the product itself would
//     refuse;
//   * it is proof of the acceptance criterion - five working EHS modules exist
//     with no new Angular component and no new .NET controller;
//   * it needs no database credentials, and it works the same against a
//     developer's laptop, a test server and production.
//
// Zero dependencies. Node 20 or newer (it uses the built-in fetch).
//
//   node tools/seed/seed.mjs --api http://localhost:5080 --password Admin@12345
//
// Safe to run twice: anything already present by code is left exactly as it is.
// ---------------------------------------------------------------------------

import { readFile, readdir } from 'node:fs/promises';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const HERE = dirname(fileURLToPath(import.meta.url));
const DATA = join(HERE, 'data');

// ------------------------------------------------------------------ options

function parseArgs(argv) {
  const options = {
    api: 'http://localhost:5080',
    user: 'admin',
    password: 'Admin@12345',
    userPassword: 'Setu@12345',
    skip: new Set(),
    publish: true,
    updateForms: false,
    verbose: false,
  };

  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    const next = () => argv[++i];

    switch (arg) {
      case '--api': options.api = next().replace(/\/+$/, ''); break;
      case '--user': options.user = next(); break;
      case '--password': options.password = next(); break;
      case '--user-password': options.userPassword = next(); break;
      case '--skip': next().split(',').forEach((part) => options.skip.add(part.trim())); break;
      case '--no-publish': options.publish = false; break;
      case '--update-forms': options.updateForms = true; break;
      case '--verbose': options.verbose = true; break;
      case '--help':
      case '-h':
        printHelp();
        process.exit(0);
        break;
      default:
        fail(`Unknown option '${arg}'. Run with --help.`);
    }
  }

  return options;
}

function printHelp() {
  console.log(`
mySetu Form Engine - EHS seed

  node tools/seed/seed.mjs [options]

  --api <url>             API base URL          (default http://localhost:5080)
  --user <name>           Admin user            (default admin)
  --password <secret>     Admin password        (default Admin@12345)
  --user-password <pw>    Password given to every seeded user
                                                (default Setu@12345)
  --skip <a,b>            Skip stages: masters, users, modules, forms
  --no-publish            Leave the seeded forms in Draft
  --update-forms          Also rewrite forms that already exist, from the
                          files here. Without it they are left alone, so
                          changes made in the builder are never overwritten.
  --verbose               Print every request
  --help                  This text

Run it again any time - it only creates what is missing.
`);
}

// ------------------------------------------------------------------ plumbing

const state = { token: null, options: null };

const counters = {
  masters: { created: 0, existing: 0 },
  masterItems: { created: 0, existing: 0 },
  users: { created: 0, existing: 0 },
  modules: { created: 0, existing: 0 },
  forms: { created: 0, existing: 0, structures: 0, published: 0 },
};

class ApiError extends Error {
  constructor(status, body, method, path) {
    const error = body?.error;
    const detail = error?.fieldErrors
      ? '\n      ' + Object.entries(error.fieldErrors)
          .map(([key, messages]) => `${key}: ${[].concat(messages).join('; ')}`)
          .join('\n      ')
      : '';

    super(`${method} ${path} -> ${status} ${error?.message ?? body?.title ?? ''}${detail}`);
    this.status = status;
    this.body = body;
  }
}

async function api(method, path, body) {
  const url = `${state.options.api}${path}`;
  const headers = { Accept: 'application/json' };

  if (body !== undefined) headers['Content-Type'] = 'application/json';
  if (state.token) headers.Authorization = `Bearer ${state.token}`;

  if (state.options.verbose) console.log(`      ${method} ${path}`);

  let response;

  try {
    response = await fetch(url, {
      method,
      headers,
      body: body === undefined ? undefined : JSON.stringify(body),
    });
  } catch (cause) {
    fail(
      `Cannot reach the API at ${state.options.api}.\n` +
      `  Start it with:  dotnet run --project backend/src/MySetu.FormEngine.Api\n` +
      `  Or point the seeder somewhere else with --api <url>.\n` +
      `  (${cause.message})`
    );
  }

  const text = await response.text();
  const payload = text ? safeJson(text) : null;

  if (!response.ok || payload?.success === false) {
    throw new ApiError(response.status, payload, method, path);
  }

  // Every endpoint answers with the ApiResponse envelope.
  return payload?.data ?? payload;
}

function safeJson(text) {
  try {
    return JSON.parse(text);
  } catch {
    return { title: text.slice(0, 200) };
  }
}

async function readJson(...parts) {
  return JSON.parse(await readFile(join(DATA, ...parts), 'utf8'));
}

function fail(message) {
  console.error(`\n  ${message}\n`);
  process.exit(1);
}

const step = (message) => console.log(`  ${message}`);
const detail = (message) => console.log(`      ${message}`);

// ------------------------------------------------------------------- stages

async function login() {
  const { user, password } = state.options;
  const tokens = await api('POST', '/api/auth/login', { userName: user, password });

  state.token = tokens.accessToken;

  const permissions = tokens.user?.permissions ?? [];
  const missing = ['master.write', 'module.write', 'form.write', 'form.publish', 'user.write']
    .filter((permission) => !permissions.includes(permission));

  if (missing.length > 0) {
    fail(
      `'${user}' cannot seed: missing permission${missing.length > 1 ? 's' : ''} ` +
      `${missing.join(', ')}.\n  Sign in as an Administrator instead.`
    );
  }

  step(`Signed in as ${tokens.user?.fullName ?? user}.`);
}

async function seedMasters() {
  const masters = await readJson('masters.json');
  const existing = await api('GET', '/api/masters?page=1&pageSize=200');
  const byCode = new Map(existing.items.map((master) => [master.code, master]));

  for (const [index, master] of masters.entries()) {
    let record = byCode.get(master.code);

    // Phase 10 — a list that hangs off another (Sub Area off Plant Area). The parent
    // list comes earlier in masters.json, so it already exists here.
    const parentRecord = master.parentMaster ? byCode.get(master.parentMaster) : null;

    if (master.parentMaster && !parentRecord) {
      throw new Error(`${master.code}: its parent list ${master.parentMaster} must come earlier in masters.json.`);
    }

    if (record) {
      counters.masters.existing++;

      // An existing list with no parent yet gets one. A parent already set is left
      // exactly as it is, whatever the file says.
      if (parentRecord && !record.parentMasterId) {
        await api('PUT', `/api/masters/${record.id}`, {
          name: record.name,
          description: record.description,
          isActive: record.isActive,
          parentMasterId: parentRecord.id,
        });
        record = { ...record, parentMasterId: parentRecord.id };
        detail(`    ${master.code} now hangs off ${master.parentMaster}`);
      }
    } else {
      record = await api('POST', '/api/masters', {
        code: master.code,
        name: master.name,
        description: master.description,
        isActive: true,
        parentMasterId: parentRecord?.id ?? null,
      });
      counters.masters.created++;
    }

    byCode.set(master.code, record);

    // The parent list's values by code, so each value can name the one it sits under.
    const parentItems = parentRecord
      ? new Map((await api('GET', `/api/masters/${parentRecord.id}/items?page=1&pageSize=200`))
          .items.map((item) => [item.code, item.id]))
      : new Map();

    const items = await api('GET', `/api/masters/${record.id}/items?page=1&pageSize=200`);
    const existingItems = new Map(items.items.map((item) => [item.code, item]));
    let added = 0;
    let linked = 0;

    for (const [position, item] of master.items.entries()) {
      const parentItemId = item.parent ? parentItems.get(item.parent) ?? null : null;

      if (item.parent && !parentItemId) {
        throw new Error(`${master.code}.${item.code}: parent value ${item.parent} is not in ${master.parentMaster}.`);
      }

      const found = existingItems.get(item.code);

      if (found) {
        counters.masterItems.existing++;

        // Fill in a missing parent; never change one already set.
        if (parentItemId && !found.parentItemId) {
          await api('PUT', `/api/masters/${record.id}/items/${found.id}`, {
            label: found.label,
            displayOrder: found.displayOrder,
            isActive: found.isActive,
            parentItemId,
          });
          linked++;
        }

        continue;
      }

      await api('POST', `/api/masters/${record.id}/items`, {
        code: item.code,
        label: item.label,
        displayOrder: (position + 1) * 10,
        isActive: true,
        parentItemId,
      });

      counters.masterItems.created++;
      added++;
    }

    detail(
      `${String(index + 1).padStart(2)}. ${master.code.padEnd(22)} ` +
      `${String(master.items.length).padStart(2)} items` +
      `${added > 0 ? ` (${added} added)` : ' (already present)'}` +
      `${linked > 0 ? ` (${linked} linked to their ${master.parentMaster})` : ''}`
    );
  }
}

async function seedUsers() {
  const users = await readJson('users.json');
  const roles = await api('GET', '/api/users/roles');
  const known = new Set((roles ?? []).map((role) => role.name ?? role));

  const existing = await api('GET', '/api/users?page=1&pageSize=200');
  const seen = new Set((existing.items ?? []).map((user) => user.userName.toLowerCase()));

  for (const user of users) {
    if (seen.has(user.userName.toLowerCase())) {
      counters.users.existing++;
      detail(`${user.userName.padEnd(14)} already present`);
      continue;
    }

    const unknown = user.roles.filter((role) => known.size > 0 && !known.has(role));

    if (unknown.length > 0) {
      fail(`User '${user.userName}' asks for role(s) that do not exist: ${unknown.join(', ')}.`);
    }

    await api('POST', '/api/users', {
      userName: user.userName,
      email: user.email,
      fullName: user.fullName,
      department: user.department,
      designation: user.designation,
      password: state.options.userPassword,
      roles: user.roles,
    });

    counters.users.created++;
    detail(`${user.userName.padEnd(14)} ${user.designation} - ${user.roles.join(' + ')}`);
  }
}

async function seedModulesAndForms() {
  const modules = await readJson('modules.json');
  const skipForms = state.options.skip.has('forms');

  const existingModules = await api('GET', '/api/modules?page=1&pageSize=200');
  const moduleByCode = new Map(existingModules.items.map((module) => [module.code, module]));

  for (const [index, module] of modules.entries()) {
    let record = moduleByCode.get(module.code);

    if (record) {
      counters.modules.existing++;
    } else {
      record = await api('POST', '/api/modules', {
        code: module.code,
        name: module.name,
        description: module.description,
        icon: module.icon,
        displayOrder: (index + 1) * 10,
        isActive: true,
        // Phase 11 — "showFormsAsTabs": true in modules.json draws the module's
        // forms as tabs above the form (the MIS monthly report does this).
        showFormsAsTabs: module.showFormsAsTabs === true,
      });
      counters.modules.created++;
    }

    detail(`${module.code.padEnd(14)} ${module.name}`);

    if (skipForms) continue;

    for (const fileName of module.forms) {
      await seedForm(record, fileName);
    }
  }
}

async function seedForm(module, fileName) {
  const definition = await readJson('forms', fileName);

  const existing = await api(
    `GET`,
    `/api/forms?page=1&pageSize=200&moduleId=${module.id}`
  );

  let form = existing.items.find((candidate) => candidate.code === definition.code);

  if (form) {
    counters.forms.existing++;

    // Phase 9 fix. This used to rewrite every existing form's structure on every
    // run, which broke the promise at the top of this file and would silently
    // undo anything an admin had changed in the builder since. Existing forms are
    // now left exactly as they are unless --update-forms asks otherwise.
    if (!state.options.updateForms) {
      detail(`  ${definition.code.padEnd(22)} already present - left as it is`);
      return;
    }
  } else {
    form = await api('POST', '/api/forms', {
      moduleId: module.id,
      code: definition.code,
      name: definition.name,
      description: definition.description,
      instructions: definition.instructions,
      displayOrder: definition.displayOrder ?? 10,
    });
    counters.forms.created++;
  }

  // A published form refuses a structure change, which is the engine protecting
  // submissions already recorded against it. Drop it back to draft, write the
  // structure, publish again - the same three clicks an admin would make.
  if (!form.canEditStructure) {
    await api('POST', `/api/forms/${form.id}/revert-to-draft`);
  }

  await api('PUT', `/api/forms/${form.id}/definition`, definition.structure);
  counters.forms.structures++;

  const contract = await api('GET', `/api/forms/${form.id}/definition`);

  if (definition.publish && state.options.publish) {
    await api('POST', `/api/forms/${form.id}/publish`);
    counters.forms.published++;
  }

  const calculated = countCalculated(definition.structure);

  detail(
    `  ${definition.code.padEnd(22)} ${String(contract.fieldCount).padStart(3)} fields, ` +
    `${String(definition.structure.sections.length).padStart(2)} sections, ` +
    `${String(calculated).padStart(2)} calculated, ` +
    `${String(definition.structure.rules.length).padStart(2)} rules` +
    `${definition.publish && state.options.publish ? ' - published' : ' - draft'}`
  );
}

function countCalculated(structure) {
  let total = 0;

  for (const section of structure.sections) {
    for (const row of section.rows) {
      for (const field of row.fields) {
        if (field.formula) total++;
        for (const column of field.columns ?? []) {
          if (column.formula) total++;
        }
      }
    }
  }

  return total;
}

// --------------------------------------------------------------------- main

async function main() {
  state.options = parseArgs(process.argv.slice(2));

  console.log('\nmySetu Form Engine - EHS reference data\n');
  step(`API      ${state.options.api}`);

  await login();

  if (!state.options.skip.has('masters')) {
    console.log('\n  Master lists');
    await seedMasters();
  }

  if (!state.options.skip.has('users')) {
    console.log('\n  Users');
    await seedUsers();
  }

  if (!state.options.skip.has('modules')) {
    console.log('\n  Modules and forms');
    await seedModulesAndForms();
  }

  console.log('\n  Summary');
  detail(`masters       ${counters.masters.created} created, ${counters.masters.existing} already there`);
  detail(`master items  ${counters.masterItems.created} created, ${counters.masterItems.existing} already there`);
  detail(`users         ${counters.users.created} created, ${counters.users.existing} already there`);
  detail(`modules       ${counters.modules.created} created, ${counters.modules.existing} already there`);
  detail(`forms         ${counters.forms.created} created, ${counters.forms.existing} already there`);
  detail(`structures    ${counters.forms.structures} written, ${counters.forms.published} published`);

  if (counters.users.created > 0) {
    console.log(
      `\n  Every seeded user signs in with the password '${state.options.userPassword}'\n` +
      `  and is asked to change it at first login.`
    );
  }

  console.log('\n  Done.\n');
}

main().catch((error) => {
  if (error instanceof ApiError) {
    fail(`The API refused a request.\n\n  ${error.message}`);
  }

  fail(error.stack ?? String(error));
});
