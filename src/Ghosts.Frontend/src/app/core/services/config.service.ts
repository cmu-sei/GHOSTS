import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { parentAddress, resolveAddress } from './address';

export interface AppConfig {
  apiUrl: string;
  n8nApiUrl: string;
  grafanaUrl: string;
}

@Injectable({
  providedIn: 'root'
})
export class ConfigService {
  private readonly http = inject(HttpClient);
  private config?: AppConfig;

  async loadConfig(): Promise<AppConfig> {
    if (this.config) {
      return this.config;
    }

    this.config = await firstValueFrom(
      // Relative to <base href>, like every address the UI requests
      this.http.get<AppConfig>('assets/config.json')
    );

    return this.config;
  }

  /** The API's address, resolved against <base href>: config.json's "api" is /ghosts/api under /ghosts. No trailing slash. */
  get apiUrl(): string {
    if (!this.config?.apiUrl) {
      throw new Error('Config not loaded. Call loadConfig() first.');
    }
    return resolveAddress(this.config.apiUrl).replace(/\/+$/, '');
  }

  /** The API's root, where /server and /swagger are: the folder its api address is in. */
  get apiRootUrl(): string {
    return parentAddress(this.apiUrl);
  }

  get n8nApiUrl(): string {
    if (!this.config?.n8nApiUrl) {
      throw new Error('n8nApiUrl is not set in config.json.');
    }
    return this.config.n8nApiUrl;
  }

  get grafanaUrl(): string {
    if (!this.config?.grafanaUrl) {
      throw new Error('grafanaUrl is not set in config.json.');
    }
    return this.config.grafanaUrl;
  }

  getConfig(): AppConfig {
    if (!this.config) {
      throw new Error('Config not loaded. Call loadConfig() first.');
    }
    return this.config;
  }
}
