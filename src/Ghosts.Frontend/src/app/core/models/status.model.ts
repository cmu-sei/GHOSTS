export interface ApiStatus {
  version: string;
  versionFile: string;
  versionEnvironment: string
  /** The commit the API was built from; absent when the build wasn't told it. */
  commit?: string | null;
  machines: number;
  groups: number;
  npcs: number;
  created: string;
}
