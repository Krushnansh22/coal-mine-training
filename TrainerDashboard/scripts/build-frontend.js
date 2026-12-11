#!/usr/bin/env node
/**
 * Builds the React trainer dashboard and copies the static bundle into
 * `TrainerDashboard/public/` so a single Vercel project can serve both:
 *
 *   /            -> the dashboard (static files in public/)
 *   /api/*       -> the Express API in server.js
 *   /health      -> the Express health route
 *
 * Vercel serves everything in `public/` from its CDN and routes the remaining
 * requests to the Express function, so no rewrites are required.
 */
'use strict';

const { execSync } = require('child_process');
const fs = require('fs');
const path = require('path');

const root = path.join(__dirname, '..');
const frontendDir = path.join(root, 'frontend');
const distDir = path.join(frontendDir, 'dist');
const publicDir = path.join(root, 'public');

function run(command) {
  console.log(`\n$ ${command}  (in ${path.relative(root, frontendDir) || '.'})`);
  execSync(command, { cwd: frontendDir, stdio: 'inherit' });
}

if (!fs.existsSync(frontendDir)) {
  console.error('frontend/ directory not found.');
  process.exit(1);
}

const hasLockfile = fs.existsSync(path.join(frontendDir, 'package-lock.json'));
run(hasLockfile ? 'npm ci' : 'npm install');
run('npm run build');

if (!fs.existsSync(path.join(distDir, 'index.html'))) {
  console.error('frontend build did not produce dist/index.html');
  process.exit(1);
}

fs.rmSync(publicDir, { recursive: true, force: true });
fs.cpSync(distDir, publicDir, { recursive: true });

console.log('\nDashboard bundled into public/');
console.log('  index.html:', fs.existsSync(path.join(publicDir, 'index.html')));
