/** FB19: a GitHub repository name, `owner/name`, as the server checks it. The one source for every check of it (OIF1). */
export const RepositoryName = /^[A-Za-z0-9][A-Za-z0-9-]{0,38}\/(?!\.{1,2}$)[A-Za-z0-9_.][A-Za-z0-9_.-]{0,99}$/

export function isRepositoryName(value: unknown): value is string {
  return typeof value === 'string' && RepositoryName.test(value)
}
