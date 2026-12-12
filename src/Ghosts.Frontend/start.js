#!/usr/bin/env node
// The dev server. GHOSTS_BASE_PATH (e.g. /ghosts) serves the app under that path, as APP_BASEHREF does in the image:
// the build's base href and the server's path both become <base>/, and proxy.conf.js forwards <base>/api to the API,
// which runs with the same PathBase.
const { spawn } = require('child_process');
const path = require('path');

// The footer's UI build, in development: the commit the working tree is at when the server starts (the image writes
// its own build.json, from its COMMIT argument). Where git can't say, there is no file.
const buildInfo = path.join(__dirname, 'public', 'build.json');
try {
  const commit = require('child_process').execFileSync('git', ['rev-parse', '--short=7', 'HEAD'], { cwd: __dirname, stdio: ['ignore', 'pipe', 'ignore'] }).toString().trim();
  require('fs').writeFileSync(buildInfo, `${JSON.stringify({ commit })}\n`);
} catch {
  require('fs').rmSync(buildInfo, { force: true });
}

const port = process.env.PORT || '4200';
const base = (process.env.GHOSTS_BASE_PATH || '').trim().replace(/^\/+|\/+$/g, '');

if (!base) {
  console.log(`Starting Angular dev server on port ${port}...`);
  const ngPath = path.join(__dirname, 'node_modules', '.bin', 'ng');
  const ng = spawn(process.platform === 'win32' ? 'ng.cmd' : ngPath, ['serve', '--host', '0.0.0.0', '--port', port], {
    stdio: 'inherit'
  });
  ng.on('exit', (code) => process.exit(code));
} else {
  // ng serve has no --base-href, so run its target with the build's base href set in memory (angular.json is untouched)
  serveUnder(`/${base}/`).catch((error) => {
    console.error(error);
    process.exit(1);
  });
}

async function serveUnder(baseHref) {
  const { Architect } = require('@angular-devkit/architect');
  const { WorkspaceNodeModulesArchitectHost } = require('@angular-devkit/architect/node');
  const { logging, schema, workspaces } = require('@angular-devkit/core');
  const { NodeJsSyncHost } = require('@angular-devkit/core/node');

  const { workspace } = await workspaces.readWorkspace(__dirname, workspaces.createWorkspaceHost(new NodeJsSyncHost()));
  const project = workspace.projects.get('Ghosts.Frontend');
  const build = project.targets.get('build');
  build.configurations = { ...build.configurations, development: { ...build.configurations.development, baseHref } };

  const registry = new schema.CoreSchemaRegistry();
  registry.addPostTransform(schema.transforms.addUndefinedDefaults);
  const architect = new Architect(new WorkspaceNodeModulesArchitectHost(workspace, __dirname), registry);
  const logger = new logging.Logger('ng serve');
  logger.subscribe((entry) => console.log(entry.message));

  console.log(`Starting Angular dev server on port ${port} under ${baseHref}...`);
  const run = await architect.scheduleTarget(
    { project: 'Ghosts.Frontend', target: 'serve', configuration: 'development' },
    { host: '0.0.0.0', port: Number(port) },
    { logger }
  );
  run.output.subscribe({
    next: (result) => { if (!result.success) console.error('The dev server reported a failure.'); },
    complete: () => process.exit(0)
  });
}
