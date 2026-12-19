import { defineConfig } from '@playwright/test';

const baseURL = 'http://127.0.0.1:52782';

export default defineConfig({
  testDir: './e2e',
  forbidOnly: !!process.env.CI,
  workers: 2,
  reporter: process.env.CI ? 'github' : 'list',
  use: {
    baseURL,
    browserName: 'chromium',
    serviceWorkers: 'block',
    trace: 'retain-on-failure',
  },
  webServer: {
    // Start Angular directly, without the development API proxy.
    command: 'node node_modules/@angular/cli/bin/ng.js serve --configuration production --host 127.0.0.1 --port 52782',
    url: baseURL,
    reuseExistingServer: false,
    timeout: 120_000,
  },
});
