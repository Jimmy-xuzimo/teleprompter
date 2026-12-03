export const applicationBase = new URL(import.meta.env.BASE_URL, location.origin)
export const outputPage = new URL('output/', applicationBase)

export const isOutputPage = (pathname: string) =>
  pathname === outputPage.pathname || pathname + '/' === outputPage.pathname
