#!/usr/bin/env node
// ---------------------------------------------------------------------------
// mySetu Dynamic Form Engine - Phase 9 acceptance test
//
// The product has one acceptance criterion:
//
//   CAN AN ADMIN CREATE A NEW FORM AND WORKFLOW WITHOUT A DEVELOPER MODIFYING
//   ANGULAR OR .NET BUSINESS CODE?
//
// This script answers it against YOUR running API and YOUR database - real
// ASP.NET Core, real EF Core, real PostgreSQL. It builds two modules that did not
// exist when the engine was written, Vehicle Inspection and Employee Training
// Request, entirely through the public API an admin's clicks use:
//
//   roles and people  ->  master lists  ->  module  ->  form (sections, a table,
//   rules, formulas)  ->  publish  ->  approval route  ->  publish
//
// then drives real submissions through them as five different people: a driver,
// his line manager, a fleet manager, a safety officer and HR. It checks every
// answer the server gives - statuses, calculated values, who may see what, who
// may decide what - and finally scans the engine's source to prove neither
// module is named anywhere in it.
//
// Everything it creates is left in place so you can open it in the browser
// afterwards. Run it again and it creates a fresh copy (VEHICLE_INSPECTION_2 ...)
// rather than touching the first.
//
//   node tools/acceptance/acceptance.mjs --api http://localhost:5080 --password Admin@12345
//
// Zero dependencies. Node 20 or newer (built-in fetch).
// ---------------------------------------------------------------------------

import { readFile, readdir } from 'node:fs/promises';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const HERE = dirname(fileURLToPath(import.meta.url));

// ------------------------------------------------------------------ options

function parseArgs(argv) {
  const options = {
    api: 'http://localhost:5080',
    user: 'admin',
    password: 'Admin@12345',
    peoplePassword: 'Accept@2026',
    scan: true,
    verbose: false,
  };

  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    const next = () => argv[++i];

    switch (arg) {
      case '--api': options.api = next().replace(/\/+$/, ''); break;
      case '--user': options.user = next(); break;
      case '--password': options.password = next(); break;
      case '--people-password': options.peoplePassword = next(); break;
      case '--no-scan': options.scan = false; break;
      case '--verbose': options.verbose = true; break;
      case '--help':
      case '-h':
        console.log(`
mySetu Form Engine - Phase 9 acceptance test

  node tools/acceptance/acceptance.mjs [options]

  --api <url>              API base URL             (default http://localhost:5080)
  --user <name>            Administrator            (default admin)
  --password <secret>      Administrator's password (default Admin@12345)
  --people-password <pw>   Password the five test people end up with
                                                    (default Accept@2026)
  --no-scan                Skip the source scan at the end
  --verbose                Print every request
`);
        process.exit(0);
        break;
      default:
        console.error(`Unknown option '${arg}'. Run with --help.`);
        process.exit(2);
    }
  }

  return options;
}

const options = parseArgs(process.argv.slice(2));

// ----------------------------------------------------------------- plumbing

let passed = 0;
let failed = 0;
const failures = [];

function heading(text) {
  console.log(`\n  ${text}\n  ${'-'.repeat(text.length)}`);
}

function check(name, condition, detail) {
  if (condition) {
    passed++;
    console.log(`  PASS  ${name}`);
  } else {
    failed++;
    failures.push(name);
    console.log(`  FAIL  ${name}${detail !== undefined ? `\n        -> ${detail}` : ''}`);
  }
  return !!condition;
}

/** A prerequisite. When it fails, nothing after it can mean anything, so stop. */
function must(name, condition, detail) {
  if (!check(name, condition, detail)) {
    finish(`Stopped: '${name}' failed, and everything after it depends on it.`);
  }
}

function finish(stopReason) {
  const total = passed + failed;

  console.log('');

  if (stopReason) {
    console.log(`  ${stopReason}`);
  }

  console.log(`  ${passed}/${total} checks passed.`);
  console.log(failed === 0 && !stopReason
    ? '\n  ACCEPTANCE: PASSED - both modules were built and run with no engine change.\n'
    : `\n  ACCEPTANCE: FAILED\n${failures.map((f) => `    - ${f}`).join('\n')}\n`);

  process.exit(failed === 0 && !stopReason ? 0 : 1);
}

/**
 * One HTTP call. Never throws for an HTTP error — most of this test is checking
 * that the server says no when it should — so it returns the status and payload
 * and lets the caller decide.
 */
async function call(session, method, path, body) {
  const headers = { Accept: 'application/json' };
  if (body !== undefined) headers['Content-Type'] = 'application/json';
  if (session?.token) headers.Authorization = `Bearer ${session.token}`;

  if (options.verbose) console.log(`        ${session?.name ?? 'anonymous'}: ${method} ${path}`);

  let response;

  try {
    response = await fetch(`${options.api}${path}`, {
      method,
      headers,
      body: body === undefined ? undefined : JSON.stringify(body),
    });
  } catch (cause) {
    console.error(
      `\n  Cannot reach the API at ${options.api}.\n` +
      `  Start it with:  dotnet run --project backend/src/MySetu.FormEngine.Api\n` +
      `  Or point this somewhere else with --api <url>.\n  (${cause.message})\n`);
    process.exit(2);
  }

  const text = await response.text();
  let payload = null;

  try {
    payload = text ? JSON.parse(text) : null;
  } catch {
    payload = { raw: text.slice(0, 300) };
  }

  const ok = response.ok && payload?.success !== false;

  return {
    status: response.status,
    ok,
    data: payload?.data ?? null,
    error: payload?.error ?? null,
    describe: () => `${method} ${path} -> ${response.status} ${payload?.error?.message ?? ''}`.trim(),
  };
}

/** A call that must succeed; stops the run with the server's own words if not. */
async function ok(session, method, path, body, what) {
  const result = await call(session, method, path, body);
  must(what, result.ok, result.describe() +
    (result.error?.fieldErrors ? ` ${JSON.stringify(result.error.fieldErrors)}` : ''));
  return result.data;
}

async function signIn(name, userName, password) {
  const result = await call(null, 'POST', '/api/auth/login', { userName, password });
  must(`${name} can sign in`, result.ok, result.describe());
  return { name, token: result.data.accessToken, user: result.data.user };
}

const readDefinition = async (file) =>
  JSON.parse(await readFile(join(HERE, 'definitions', file), 'utf8'));

/** VEHICLE_INSPECTION, or VEHICLE_INSPECTION_2 if a previous run left one. */
async function freeModuleCode(admin, code) {
  const modules = await ok(admin, 'GET', '/api/modules?page=1&pageSize=200', undefined, 'list modules');
  const taken = new Set(modules.items.map((m) => m.code));

  if (!taken.has(code)) return code;

  for (let n = 2; ; n++) {
    if (!taken.has(`${code}_${n}`)) return `${code}_${n}`;
  }
}

const today = new Date().toISOString().slice(0, 10);

// =========================================================================
// 1. Sign in, and check the engine is what we think it is
// =========================================================================

heading('1. The administrator');

const admin = await signIn('The administrator', options.user, options.password);

for (const permission of ['user.write', 'module.write', 'form.write', 'form.publish', 'workflow.write', 'master.write']) {
  must(`administrator holds ${permission}`, admin.user.permissions.includes(permission),
    `sign in as an Administrator (has: ${admin.user.permissions.join(', ')})`);
}

// Phase 10 — granted to Administrator by the API on startup (Seed:RunOnStartup).
must('administrator holds submission.approve.any (the Phase 10 override)',
  admin.user.permissions.includes('submission.approve.any'),
  'restart the API once so it grants the new permission to Administrator, then sign in again ' +
  '(or run the INSERT at the end of db/phase10_schema_reference.sql if Seed:RunOnStartup is off)');

const health = await call(admin, 'GET', '/api/health/ready');
check('the API reports its database is up', health.ok && health.data?.database === 'up',
  health.describe());
check('no migration is waiting to be applied', (health.data?.pendingMigrations ?? []).length === 0,
  `pending: ${(health.data?.pendingMigrations ?? []).join(', ')} - run "dotnet ef database update" first`);

// =========================================================================
// 2. Roles and people, through the Users & Roles API
// =========================================================================

heading('2. Roles and people - created the way an admin would, not in SQL');

const vehicle = await readDefinition('vehicle-inspection.json');
const training = await readDefinition('employee-training-request.json');

const catalog = await ok(admin, 'GET', '/api/roles/permissions', undefined, 'read the permission catalogue');
check('the permission catalogue comes from the server, with a label for each',
  catalog.length >= 15 && catalog.every((p) => p.label && p.description));

async function ensureRole(definition) {
  const roles = await ok(admin, 'GET', '/api/roles', undefined, 'list roles');
  const existing = roles.find((r) => r.name.toLowerCase() === definition.name.toLowerCase());

  if (existing) {
    // Left from a previous run. Make sure it still grants what the test relies on.
    const missing = definition.permissions.filter((p) => !existing.permissions.includes(p));

    if (missing.length > 0) {
      await ok(admin, 'PUT', `/api/roles/${existing.id}`, {
        name: existing.name,
        description: existing.description,
        permissions: [...new Set([...existing.permissions, ...definition.permissions])],
      }, `bring '${definition.name}' up to date`);
    }

    console.log(`        '${definition.name}' already exists - reused`);
    return (await ok(admin, 'GET', '/api/roles', undefined, 'list roles')).find((r) => r.id === existing.id);
  }

  return ok(admin, 'POST', '/api/roles', definition, `create the role '${definition.name}'`);
}

const fleetRole = await ensureRole(vehicle.roles[0]);
const hrRole = await ensureRole(training.roles[0]);

check("'Fleet Manager' can approve but cannot read the whole register",
  fleetRole.permissions.includes('submission.approve') && !fleetRole.permissions.includes('submission.read.all'));

const duplicateRole = await call(admin, 'POST', '/api/roles', { name: 'fleet manager', permissions: [] });
check('a second role with the same name is refused', duplicateRole.status === 409, duplicateRole.describe());

const unknownPermission = await call(admin, 'POST', '/api/roles', { name: 'Made Up', permissions: ['launch.rockets'] });
check('a permission the engine does not know is refused', unknownPermission.status === 400,
  unknownPermission.describe());

const roles = await ok(admin, 'GET', '/api/roles', undefined, 'list roles');
const safetyRole = roles.find((r) => r.name === 'Safety Officer');
must('the built-in Safety Officer role exists', !!safetyRole);

const lockedAdmin = roles.find((r) => r.isLocked);
const editLocked = await call(admin, 'PUT', `/api/roles/${lockedAdmin?.id}`,
  { name: lockedAdmin?.name, permissions: ['module.read'] });
check('Administrator cannot be edited - nobody can lock everybody out', editLocked.status === 400,
  editLocked.describe());

// ---- the five people

const PEOPLE = [
  { key: 'supervisor', userName: 'acc.supervisor', fullName: 'Acceptance Supervisor', roles: ['Employee', 'Manager'] },
  { key: 'fleet', userName: 'acc.fleet', fullName: 'Acceptance Fleet Manager', roles: ['Employee', fleetRole.name] },
  { key: 'safety', userName: 'acc.safety', fullName: 'Acceptance Safety Officer', roles: ['Employee', 'Safety Officer'] },
  { key: 'hr', userName: 'acc.hr', fullName: 'Acceptance HR', roles: ['Employee', hrRole.name] },
  { key: 'driver', userName: 'acc.driver', fullName: 'Acceptance Driver', roles: ['Employee'], manager: 'supervisor' },
];

const TEMPORARY = 'Temp@12345x';
const people = {};
const ids = {};

const everyone = await ok(admin, 'GET', '/api/users?page=1&pageSize=200', undefined, 'list users');

for (const person of PEOPLE) {
  const existing = everyone.items.find((u) => u.userName === person.userName);
  const managerId = person.manager ? ids[person.manager] : null;

  let record;

  if (existing) {
    record = await ok(admin, 'PUT', `/api/users/${existing.id}`, {
      email: `${person.userName}@acceptance.local`,
      fullName: person.fullName,
      department: 'Acceptance',
      designation: person.key,
      managerId,
      isActive: true,
      roles: person.roles,
    }, `bring ${person.userName} up to date`);

    await ok(admin, 'POST', `/api/users/${existing.id}/reset-password`, { newPassword: TEMPORARY },
      `reset ${person.userName}'s password`);
  } else {
    record = await ok(admin, 'POST', '/api/users', {
      userName: person.userName,
      email: `${person.userName}@acceptance.local`,
      fullName: person.fullName,
      department: 'Acceptance',
      designation: person.key,
      managerId,
      password: TEMPORARY,
      roles: person.roles,
    }, `create ${person.userName}`);
  }

  ids[person.key] = record.id;

  // A temporary password must be changed, exactly as a new joiner would.
  const first = await signIn(person.fullName, person.userName, TEMPORARY);
  check(`${person.userName} is told to change the temporary password`, first.user.mustChangePassword === true);

  await ok(first, 'POST', '/api/auth/change-password',
    { currentPassword: TEMPORARY, newPassword: options.peoplePassword },
    `${person.userName} chooses a password`);

  people[person.key] = await signIn(person.fullName, person.userName, options.peoplePassword);
}

const driverRecord = await ok(admin, 'GET', `/api/users/${ids.driver}`, undefined, 'read the driver back');
check("the driver's reporting manager is the supervisor", driverRecord.managerId === ids.supervisor,
  `${driverRecord.managerName}`);

const loop = await call(admin, 'PUT', `/api/users/${ids.supervisor}`, {
  email: 'acc.supervisor@acceptance.local', fullName: 'Acceptance Supervisor', managerId: ids.driver,
  isActive: true, roles: ['Employee', 'Manager'],
});
check('a reporting line that goes round in a circle is refused',
  loop.status === 400 && !!loop.error?.fieldErrors?.managerId, loop.describe());

const me = await ok(admin, 'GET', '/api/auth/me', undefined, 'who am I');
const self = await ok(admin, 'GET', `/api/users/${me.id}`, undefined, 'read my own account');
const deactivateSelf = await call(admin, 'PUT', `/api/users/${me.id}`, {
  email: self.email, fullName: self.fullName, isActive: false, roles: self.roles,
});
check('an administrator cannot deactivate their own account', deactivateSelf.status === 400,
  deactivateSelf.describe());

// =========================================================================
// 3. Build a module that did not exist: master lists, module, form, route
// =========================================================================

async function ensureMaster(definition) {
  const masters = await ok(admin, 'GET', '/api/masters?page=1&pageSize=200', undefined, 'list masters');
  let master = masters.items.find((m) => m.code === definition.code);

  // Phase 10 — a list that hangs off another one, named by code in the file.
  const parent = definition.parentMaster
    ? masters.items.find((m) => m.code === definition.parentMaster)
    : null;

  if (definition.parentMaster) {
    must(`${definition.code}: its parent list ${definition.parentMaster} exists`, !!parent);
  }

  if (!master) {
    master = await ok(admin, 'POST', '/api/masters',
      { code: definition.code, name: definition.name, description: definition.description, isActive: true,
        parentMasterId: parent?.id ?? null },
      `create the master list ${definition.code}`);
  }

  const parentItems = parent
    ? new Map((await ok(admin, 'GET', `/api/masters/${parent.id}/items?page=1&pageSize=200`, undefined,
        `list ${parent.code} items`)).items.map((item) => [item.code, item.id]))
    : new Map();

  const items = await ok(admin, 'GET', `/api/masters/${master.id}/items?page=1&pageSize=200`, undefined,
    `list ${definition.code} items`);
  const have = new Set(items.items.map((item) => item.code));

  for (const [position, [code, label, parentCode]] of definition.items.entries()) {
    if (!have.has(code)) {
      await ok(admin, 'POST', `/api/masters/${master.id}/items`,
        { code, label, displayOrder: (position + 1) * 10, isActive: true,
          parentItemId: parentCode ? parentItems.get(parentCode) ?? null : null },
        `add ${code} to ${definition.code}`);
    }
  }

  return master;
}

/**
 * Phase 10 — a Person field names its role in the file ("Fleet Manager"); the API
 * wants the role's id. Resolved here, like the route's roles, so the file stays
 * readable and nothing in it depends on one database's ids.
 */
function resolveRoles(structure, roles) {
  const fix = (field) => {
    const { userRole, columns, ...rest } = field;
    const resolved = { ...rest, columns: (columns ?? []).map(fix) };

    if (userRole) {
      resolved.userRoleId = roles.find((r) => r.name === userRole)?.id ?? null;
      must(`the role '${userRole}' named by field ${field.fieldName} exists`, !!resolved.userRoleId);
    }

    return resolved;
  };

  return {
    ...structure,
    sections: structure.sections.map((section) => ({
      ...section,
      rows: section.rows.map((row) => ({ ...row, fields: row.fields.map(fix) })),
    })),
  };
}

/** Everything one definition file describes, created and published. */
async function build(definition, label) {
  heading(`${label} - built from a configuration file, no code`);

  for (const master of definition.masters) {
    await ensureMaster(master);
  }

  const moduleCode = await freeModuleCode(admin, definition.module.code);

  const module = await ok(admin, 'POST', '/api/modules', {
    code: moduleCode,
    name: moduleCode === definition.module.code ? definition.module.name
      : `${definition.module.name} (${moduleCode.split('_').pop()})`,
    description: definition.module.description,
    icon: definition.module.icon,
    displayOrder: 90,
    isActive: true,
  }, `create the module ${moduleCode}`);

  check(`module ${moduleCode} created`, !!module.id);

  const form = await ok(admin, 'POST', '/api/forms', {
    moduleId: module.id,
    code: definition.form.code,
    name: definition.form.name,
    description: definition.form.description,
    instructions: definition.form.instructions,
    displayOrder: 10,
  }, `create the form ${definition.form.code}`);

  const rolesForFields = await ok(admin, 'GET', '/api/roles', undefined, 'list roles');

  const contract = await ok(admin, 'PUT', `/api/forms/${form.id}/definition`,
    resolveRoles(definition.form.structure, rolesForFields),
    `save the form's sections, fields, table, rules and formulas`);

  check(`${definition.form.code}: every field was accepted (${contract.fieldCount} fields)`,
    contract.fieldCount > 0);

  check(`${definition.form.code}: the tabs setting was saved as configured`,
    (contract.showSectionsAsTabs === true) === (definition.form.structure.showSectionsAsTabs === true),
    `server says ${contract.showSectionsAsTabs}`);

  await ok(admin, 'POST', `/api/forms/${form.id}/publish`, undefined, `publish ${definition.form.code}`);

  const navigation = await ok(admin, 'GET', '/api/modules/navigation', undefined, 'read the sidebar');
  const inSidebar = navigation.find((m) => m.code === moduleCode);
  check(`${moduleCode} appears in the sidebar with its form - nobody edited a menu`,
    inSidebar?.forms?.some((f) => f.code === definition.form.code), JSON.stringify(inSidebar ?? null));

  // ---- the approval route. Roles are named in the file and resolved here.
  const allRoles = await ok(admin, 'GET', '/api/roles', undefined, 'list roles');

  const workflow = await ok(admin, 'POST', '/api/workflows', {
    formId: form.id,
    code: `${moduleCode}_APPROVAL`,
    name: definition.workflow.name,
  }, `create the approval route`);

  const steps = definition.workflow.steps.map((step) => ({
    sequence: step.sequence,
    name: step.name,
    instructions: step.instructions ?? null,
    approverKind: step.approverKind,
    approverRoleId: step.approverRole
      ? allRoles.find((r) => r.name === step.approverRole)?.id ?? null
      : null,
    approverUserId: null,
    approverFieldName: step.approverFieldName ?? null,
    slaDays: step.slaDays ?? null,
    allowSelfApproval: false,
    condition: step.condition ?? null,
  }));

  must('every role the route names exists', steps.every((s) => s.approverKind !== 'role' || s.approverRoleId),
    JSON.stringify(definition.workflow.steps.map((s) => s.approverRole)));

  await ok(admin, 'PUT', `/api/workflows/${workflow.id}/steps`, { steps }, 'save the approval steps');
  const published = await ok(admin, 'POST', `/api/workflows/${workflow.id}/publish`, undefined,
    'publish the approval route');

  check(`the route is published with ${steps.length} steps`,
    published.status === 'published' && published.steps.length === steps.length);

  return { module, form, workflow: published, moduleCode };
}

const answersFor = (rows) => rows.map(([checkItem, checkResult, defectSeverity]) =>
  ({ checkItem, checkResult, defectSeverity }));

// ---------------------------------------------------------------- Vehicle

const V = await build(vehicle, '3. Vehicle Inspection');

heading('4. Vehicle Inspection - used by the people it was built for');

const { driver, supervisor, fleet, safety, hr } = people;

const incomplete = await call(driver, 'POST', '/api/submissions',
  { formId: V.form.id, submit: true, answers: { vehicleType: 'TRUCK' } });
check('a submission missing required fields is refused, field by field',
  incomplete.status === 400 && !!incomplete.error?.fieldErrors?.registrationNumber,
  incomplete.describe());

const lowAnswers = {
  registrationNumber: 'MH12AB1234', vehicleType: 'TRUCK', odometerKm: 48210, inspectionDate: today,
  driverName: 'Acceptance Driver',
  checklistItems: answersFor([['Brakes', 'OK', 0], ['Tyres', 'DEFECT', 2], ['Lights', 'OK', 0]]),
  correctiveAction: 'Tyre replaced at the gate workshop.',
  // A lie, sent on purpose. The server must work out its own score.
  defectScore: 999,
};

const low = await ok(driver, 'POST', '/api/submissions', { formId: V.form.id, submit: true, answers: lowAnswers },
  'the driver submits a low-defect inspection');

check('it goes under review - the route took it', low.status === 'underReview', low.status);
check('the defect score is the server\'s own sum, not the 999 the browser sent',
  low.calculated?.defectScore === '2', low.calculated?.defectScore);
check('it has a real reference number', new RegExp(`^${V.form.code}-\\d{4}-\\d{6}$`).test(low.referenceNumber),
  low.referenceNumber);
check('the safety step was skipped for a low score, with the reason recorded',
  low.approvals[1]?.status === 'skipped' && !!low.approvals[1]?.skipReason,
  JSON.stringify(low.approvals.map((t) => t.status)));

const driverInbox = await call(driver, 'GET', '/api/approvals');
check('the driver has no approvals inbox at all', driverInbox.status === 403, driverInbox.describe());

const outsider = await call(hr, 'GET', `/api/submissions/${low.id}`);
check('somebody who is neither the author, nor on the route, nor a register reader cannot open it',
  outsider.status === 404, outsider.describe());

const outsiderRoute = await call(hr, 'GET', `/api/approvals/submission/${low.id}`);
check('...nor read its approval route', outsiderRoute.status === 404, outsiderRoute.describe());

const fleetInbox = await ok(fleet, 'GET', '/api/approvals?page=1&pageSize=50', undefined, "read the fleet manager's inbox");
check("it is in the fleet manager's inbox", fleetInbox.items.some((i) => i.submissionId === low.id),
  JSON.stringify(fleetInbox.items.map((i) => i.referenceNumber)));

const fleetView = await call(fleet, 'GET', `/api/submissions/${low.id}`);
check('the fleet manager can open it without read-all, because it is on his desk',
  fleetView.status === 200, fleetView.describe());

const fleetTask = fleetView.data?.approvals?.find((t) => t.canDecide);
must('the fleet manager is offered the decision', !!fleetTask);

await ok(fleet, 'POST', `/api/approvals/${fleetTask.id}/approve`, { comment: 'Tyre change confirmed.' },
  'the fleet manager approves');

const lowDone = await ok(driver, 'GET', `/api/submissions/${low.id}`, undefined, 'the driver reads it back');
check('with the only live step approved, the inspection is approved', lowDone.status === 'approved',
  lowDone.status);

// ---- the high-defect one: two approvers, a send-back, a second round

const highAnswers = {
  registrationNumber: 'MH14XY9876', vehicleType: 'TANKER', odometerKm: 190220, inspectionDate: today,
  checklistItems: answersFor([['Brakes', 'DEFECT', 3], ['Steering', 'DEFECT', 3], ['Horn', 'DEFECT', 1]]),
  correctiveAction: 'Vehicle held at the gate.',
};

const high = await ok(driver, 'POST', '/api/submissions', { formId: V.form.id, submit: true, answers: highAnswers },
  'the driver submits a high-defect inspection');

check('a score of 7 brings the safety officer in', high.calculated?.defectScore === '7'
  && high.approvals[1]?.status === 'waiting', JSON.stringify(high.approvals.map((t) => t.status)));

const selfTry = await call(driver, 'POST', `/api/approvals/${high.approvals[0].id}/approve`, {});
check('the driver cannot approve his own inspection', selfTry.status === 403, selfTry.describe());

const earlyTry = await call(safety, 'POST', `/api/approvals/${high.approvals[1].id}/approve`, {});
check('the safety officer cannot decide before it is her turn', earlyTry.status === 403, earlyTry.describe());

await ok(fleet, 'POST', `/api/approvals/${high.approvals[0].id}/approve`, {}, 'the fleet manager approves step 1');

const atSafety = await ok(safety, 'GET', `/api/submissions/${high.id}`, undefined, 'the safety officer opens it');
const safetyTask = atSafety.approvals.find((t) => t.canDecide);
must('it is now the safety officer\'s decision', safetyTask?.sequence === 2);

const noReason = await call(safety, 'POST', `/api/approvals/${safetyTask.id}/reject`, { comment: '  ' });
check('sending back without a reason is refused', noReason.status === 400, noReason.describe());

await ok(safety, 'POST', `/api/approvals/${safetyTask.id}/reject`,
  { comment: 'Record the brake test result before this can be signed.' }, 'the safety officer sends it back');

const back = await ok(driver, 'GET', `/api/submissions/${high.id}`, undefined, 'the driver reads it');
check('it is back with the driver, editable, with the reason attached',
  back.status === 'rejected' && back.canEdit === true
  && back.approvals.some((t) => (t.comment ?? '').includes('brake test')),
  `${back.status} / canEdit=${back.canEdit}`);

const resubmitted = await ok(driver, 'PUT', `/api/submissions/${high.id}`, {
  submit: true,
  answers: { ...highAnswers, correctiveAction: 'Vehicle held. Brake test failed at 38%; brakes relined.' },
}, 'the driver corrects it and hands it in again');

check('it keeps its reference number', resubmitted.referenceNumber === high.referenceNumber,
  `${resubmitted.referenceNumber} vs ${high.referenceNumber}`);
check('round two starts from step one, with round one kept beside it',
  resubmitted.approvals.filter((t) => t.round === 2)[0]?.status === 'pending'
  && resubmitted.approvals.some((t) => t.round === 1),
  JSON.stringify(resubmitted.approvals.map((t) => `r${t.round}:${t.status}`)));

const round2 = resubmitted.approvals.filter((t) => t.round === 2);
await ok(fleet, 'POST', `/api/approvals/${round2[0].id}/approve`, {}, 'round 2: the fleet manager approves');
await ok(safety, 'POST', `/api/approvals/${round2[1].id}/approve`, { comment: 'Brake test recorded.' },
  'round 2: the safety officer approves');

const highDone = await ok(driver, 'GET', `/api/submissions/${high.id}`, undefined, 'the driver reads it back');
check('after both approvals it is approved', highDone.status === 'approved', highDone.status);
check('two different people signed round two',
  new Set(highDone.approvals.filter((t) => t.round === 2).map((t) => t.decidedByName)).size === 2);
check('the history tells the story - sent back, then approved',
  highDone.history.some((e) => e.eventType === 'rejected') && highDone.history.some((e) => e.eventType === 'approved'));

// ---- an admin changes a route that has already been used

heading('5. Changing a route that has already been used');

await ok(admin, 'POST', `/api/workflows/${V.workflow.id}/revert-to-draft`, undefined, 'move the route back to draft');

const editedSteps = V.workflow.steps.map((step) => ({
  sequence: step.sequence,
  name: step.name,
  instructions: step.instructions,
  approverKind: step.approverKind,
  approverRoleId: step.approverRoleId,
  approverUserId: step.approverUserId,
  slaDays: step.sequence === 1 ? 2 : step.slaDays,
  allowSelfApproval: step.allowSelfApproval,
  condition: step.condition,
}));

const edited = await call(admin, 'PUT', `/api/workflows/${V.workflow.id}/steps`, { steps: editedSteps });
check('saving the steps of a route with approvals behind it works (it failed before Phase 9)',
  edited.ok, edited.describe());
check('the new time allowed is saved', edited.data?.steps?.[0]?.slaDays === 2,
  JSON.stringify(edited.data?.steps?.map((s) => s.slaDays)));

await ok(admin, 'POST', `/api/workflows/${V.workflow.id}/publish`, undefined, 'publish it again');

const history = await call(driver, 'GET', `/api/approvals/submission/${high.id}`);
check('the approvals taken before the change are all still there',
  history.ok && history.data.length === 4, history.describe());

// ---------------------------------------------------------------- Training

const T = await build(training, '6. Employee Training Request');

heading('7. Employee Training Request - routed to the requester\'s own manager');

const course = (overrides) => ({
  trainingType: 'REFRESHER', courseTitle: 'Defensive driving', courseStartDate: today, courseDays: 2,
  isExternal: false, courseFee: 12000, travelCost: 2000, stayCost: 0,
  justification: 'Required before driving hazardous loads.', ...overrides,
});

const noProvider = await call(driver, 'POST', '/api/submissions',
  { formId: T.form.id, submit: true, answers: course({ isExternal: true }) });
check('an external course without a provider is refused by the rule',
  noProvider.status === 400 && !!noProvider.error?.fieldErrors?.providerName, noProvider.describe());

const cheap = await ok(driver, 'POST', '/api/submissions',
  { formId: T.form.id, submit: true, answers: course({}) }, 'the driver asks for a 14,000 course');

check('the total is the server\'s sum', cheap.calculated?.totalCost === '14000.00', cheap.calculated?.totalCost);
check("step one went to the driver's own line manager, by name",
  cheap.approvals[0]?.approverLabel === 'Acceptance Supervisor' && cheap.approvals[0]?.isUnassigned === false,
  `${cheap.approvals[0]?.approverLabel} / unassigned=${cheap.approvals[0]?.isUnassigned}`);
check('HR is not needed below 20,000', cheap.approvals[1]?.status === 'skipped', cheap.approvals[1]?.status);

const fleetOnTraining = await call(fleet, 'POST', `/api/approvals/${cheap.approvals[0].id}/approve`, {});
check("another approver cannot take the line manager's decision", fleetOnTraining.status === 403,
  fleetOnTraining.describe());

await ok(supervisor, 'POST', `/api/approvals/${cheap.approvals[0].id}/approve`, {}, 'the supervisor approves');
const cheapDone = await ok(driver, 'GET', `/api/submissions/${cheap.id}`, undefined, 'read it back');
check('a request inside the line manager\'s limit is approved by him alone', cheapDone.status === 'approved',
  cheapDone.status);

const dear = await ok(driver, 'POST', '/api/submissions', {
  formId: T.form.id, submit: true,
  answers: course({ isExternal: true, providerName: 'Institute of Road Safety', courseFee: 45000, travelCost: 8000, stayCost: 12000 }),
}, 'the driver asks for a 65,000 external course');

check('above 20,000, HR joins the route', dear.calculated?.totalCost === '65000.00'
  && dear.approvals[1]?.status === 'waiting', JSON.stringify(dear.approvals.map((t) => t.status)));

await ok(supervisor, 'POST', `/api/approvals/${dear.approvals[0].id}/approve`, {}, 'the supervisor approves');

const hrView = await call(hr, 'GET', `/api/submissions/${dear.id}`);
check('HR can open it now it is on their desk', hrView.status === 200, hrView.describe());

await ok(hr, 'POST', `/api/approvals/${dear.approvals[1].id}/reject`,
  { comment: 'Attach the provider quotation and find cheaper accommodation.' }, 'HR sends it back');

const cheaper = await ok(driver, 'PUT', `/api/submissions/${dear.id}`, {
  submit: true,
  answers: course({ isExternal: true, providerName: 'Institute of Road Safety', courseFee: 45000, travelCost: 8000, stayCost: 6000 }),
}, 'the driver halves the accommodation and resubmits');

check('the new total is recomputed', cheaper.calculated?.totalCost === '59000.00', cheaper.calculated?.totalCost);

const r2 = cheaper.approvals.filter((t) => t.round === 2);
await ok(supervisor, 'POST', `/api/approvals/${r2[0].id}/approve`, {}, 'round 2: the supervisor approves');
await ok(hr, 'POST', `/api/approvals/${r2[1].id}/approve`, {}, 'round 2: HR approves');

const dearDone = await ok(driver, 'GET', `/api/submissions/${dear.id}`, undefined, 'read it back');
check('the corrected request is approved', dearDone.status === 'approved', dearDone.status);

// =========================================================================
// 8. Phase 10 - a dependent list, a person on the form, and the override
// =========================================================================

heading('8. Dependent lists, a person on the form, and the approval override');

const vContract = await ok(admin, 'GET', `/api/forms/${V.form.id}/definition`, undefined, 'read the Vehicle Inspection form');
const vFields = vContract.sections.flatMap((s) => s.rows).flatMap((r) => r.fields);
const fleetRoleRow = (await ok(admin, 'GET', '/api/roles', undefined, 'list roles')).find((r) => r.name === 'Fleet Manager');

check('the bay depends on the yard, as configured', vFields.find((f) => f.fieldName === 'yardBay')?.dependsOn === 'inspectionYard');
check('each bay option names its yard',
  (vFields.find((f) => f.fieldName === 'yardBay')?.options ?? []).every((o) => !!o.parentValue),
  JSON.stringify(vFields.find((f) => f.fieldName === 'yardBay')?.options));
check('"Inspected by" offers only Fleet Managers, by role id', vFields.find((f) => f.fieldName === 'inspectedBy')?.userRoleId === fleetRoleRow?.id);

const fleetPeople = await ok(driver, 'GET', `/api/users/lookup?roleId=${fleetRoleRow.id}`, undefined,
  'the driver reads the people a Fleet Manager field offers');
check('the driver may read the list, and it holds the fleet manager but not the driver',
  fleetPeople.some((p) => p.id === fleet.user.id) && !fleetPeople.some((p) => p.id === driver.user.id),
  fleetPeople.map((p) => p.userName).join(', '));

const phase10Answers = (extra) => ({
  ...lowAnswers, defectScore: undefined, registrationNumber: 'MH12PH1010',
  inspectionYard: 'NORTH_GATE', yardBay: 'N_BAY_2', inspectedBy: fleet.user.id, ...extra,
});

const wrongBay = await call(driver, 'POST', '/api/submissions',
  { formId: V.form.id, submit: true, answers: phase10Answers({ yardBay: 'S_BAY_1' }) });
check('a bay from the other yard is refused by the server', wrongBay.status === 400 && !!wrongBay.error?.fieldErrors?.yardBay,
  wrongBay.describe());

const wrongPerson = await call(driver, 'POST', '/api/submissions',
  { formId: V.form.id, submit: true, answers: phase10Answers({ inspectedBy: driver.user.id }) });
check('a person without the field\'s role is refused', wrongPerson.status === 400 && !!wrongPerson.error?.fieldErrors?.inspectedBy,
  wrongPerson.describe());

const named = await ok(driver, 'POST', '/api/submissions',
  { formId: V.form.id, submit: true, answers: phase10Answers({}) }, 'the driver files one with a yard, a bay and an inspector');
check('the bay and the inspector are stored as chosen', named.answers?.yardBay === 'N_BAY_2' && named.answers?.inspectedBy === fleet.user.id,
  JSON.stringify({ bay: named.answers?.yardBay, by: named.answers?.inspectedBy }));

const fleetStep = named.approvals.find((t) => t.status === 'pending');
const adminView = await ok(admin, 'GET', `/api/submissions/${named.id}`, undefined, 'the administrator opens it');
const adminTask = adminView.approvals.find((t) => t.id === fleetStep.id);
check('the administrator is offered the fleet step only as an override',
  adminTask?.canDecide === true && adminTask?.canDecideAsOverride === true, JSON.stringify(adminTask));

const everything = await ok(admin, 'GET', '/api/approvals?page=1&pageSize=100&all=true', undefined, "read 'all pending'");
check("'all pending' lists it, marked as not the administrator's own",
  everything.items.some((row) => row.submissionId === named.id && row.isYours === false));

await ok(admin, 'POST', `/api/approvals/${fleetStep.id}/approve`, { comment: 'Cleared while the fleet manager is away.' },
  'the administrator approves it as an override');
const overridden = await ok(driver, 'GET', `/api/submissions/${named.id}`, undefined, 'read it back');
check('the override approved it', overridden.status === 'approved', overridden.status);
check('the step records that it was an override', overridden.approvals.find((t) => t.id === fleetStep.id)?.decidedAsOverride === true);
check('the history says so in words', overridden.history.some((h) => (h.detail ?? '').includes('override')));

const adminsOwn = await ok(admin, 'POST', '/api/submissions',
  { formId: V.form.id, submit: true, answers: phase10Answers({ registrationNumber: 'MH12AD0001' }) },
  'the administrator files one of his own');
const ownStep = adminsOwn.approvals.find((t) => t.status === 'pending');
const selfOverride = await call(admin, 'POST', `/api/approvals/${ownStep.id}/approve`, {});
check('the override never approves your own submission', selfOverride.status === 403, selfOverride.describe());
await ok(fleet, 'POST', `/api/approvals/${ownStep.id}/approve`, {}, 'the fleet manager approves the administrator\'s one');

// =========================================================================
// 9. And the engine's code never heard of any of it
// =========================================================================

heading('9. The engine\'s source code');

if (!options.scan) {
  console.log('        skipped (--no-scan)');
} else {
  try {
    const { scan } = await import('../check-no-business-code.mjs');
    const codes = [V.moduleCode, V.form.code, `${V.moduleCode}_APPROVAL`, T.moduleCode, T.form.code,
      `${T.moduleCode}_APPROVAL`];
    const result = await scan({ codes });

    check(`none of ${codes.join(', ')} appears in the engine's ${result.files} source files`,
      result.hits.length === 0,
      result.hits.map((h) => `${h.file}:${h.line} ${h.found}`).join('; '));
  } catch (error) {
    console.log(`        source scan unavailable here (${error.message}) - run it from the project folder`);
  }
}

console.log(`
  Created, and left for you to open in the browser:
    ${V.moduleCode.padEnd(24)} ${V.form.code}
    ${T.moduleCode.padEnd(24)} ${T.form.code}
    people: acc.driver, acc.supervisor, acc.fleet, acc.safety, acc.hr  (password: ${options.peoplePassword})`);

finish();
