// expo-router giả cho kiểm thử: ghi lại điều hướng để kiểm.
export const pushed: string[] = [];
export const router = {
  push: (h: string) => pushed.push(h),
  navigate: (h: string) => pushed.push(h),
  replace: (h: string) => pushed.push(h),
  back: () => undefined,
  canGoBack: () => true,
};
export const useRouter = () => router;
let params: Record<string, string> = {};
export const setParams = (p: Record<string, string>) => {
  params = p;
};
export const useLocalSearchParams = () => params;
export const usePathname = () => "/";
export const Stack = () => null;
export const Link = () => null;
