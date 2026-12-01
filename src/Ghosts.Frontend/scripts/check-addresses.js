#!/usr/bin/env node
// Every address the UI requests is relative to <base href>, so GHOSTS works under a path (APP_BASEHREF). This fails
// when a request address in src/ starts with /api, /assets, /hubs or /server. A line that only compares paths says
// so with "address-check: ok".
const fs = require('fs');
const path = require('path');

const root = path.join(__dirname, '..', 'src');
const pattern = /["'`](\/(api|assets|hubs|server))([/?"'`]|$)/;
const problems = [];

(function walk(dir) {
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const file = path.join(dir, entry.name);
    if (entry.isDirectory()) walk(file);
    else if (/\.(ts|html|scss|css)$/.test(entry.name) && !entry.name.endsWith('.spec.ts')) {
      fs.readFileSync(file, 'utf8').split('\n').forEach((line, i) => {
        if (pattern.test(line) && !line.includes('address-check: ok')) problems.push(`${path.relative(root, file)}:${i + 1}: ${line.trim()}`);
      });
    }
  }
})(root);

if (problems.length) {
  console.error('These addresses start with "/", so they miss the base path. Make them relative (see core/services/address.ts):');
  for (const p of problems) console.error('  ' + p);
  process.exit(1);
}
console.log('Addresses: every request is relative to <base href>.');
