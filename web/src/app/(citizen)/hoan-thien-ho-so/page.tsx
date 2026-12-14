import { Suspense } from "react";
import { LoadingState } from "@/design";
import { OnboardingPage } from "@/features/citizen/onboarding/OnboardingPage";
import { OnboardingShell } from "@/features/citizen/onboarding/OnboardingShell";
import { CitizenGate } from "@/features/citizen/session/CitizenGate";

export const metadata = { title: "Hoàn thiện thông tin tài khoản" };

export default function Page() {
  return (
    <OnboardingShell>
      <Suspense fallback={<LoadingState label="Đang tải" />}>
        <CitizenGate>
          <OnboardingPage />
        </CitizenGate>
      </Suspense>
    </OnboardingShell>
  );
}
