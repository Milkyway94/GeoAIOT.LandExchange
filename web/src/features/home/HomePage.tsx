import { HomeCoverage, HomeStats } from "./HomeCoverage";
import { HomeListings } from "./HomeListings";
import { HomeNotices } from "./HomeNotices";
import { HomeSearch } from "./HomeSearch";
import {
  HomeAiWip,
  HomeGuides,
  HomeLegal,
  HomeProcess,
  HomeQuickAccess,
  HomeWhy,
} from "./HomeStatic";

/**
 * C-01 Trang chủ — khung theo Main.dc.html. Mỗi khối có trạng thái riêng; lỗi một khối không làm
 * trắng trang (docs/07 C-01). Khối "Phạm vi triển khai" và số liệu tổng hợp lấy từ /digitization-coverage.
 */
export function HomePage() {
  return (
    <div className="h-home">
      <HomeSearch />
      <HomeQuickAccess />
      <HomeStats />
      <HomeWhy />
      <div className="c-section h-columns">
        <HomeListings />
        <div className="h-columns__side">
          <HomeNotices />
          <HomeGuides />
        </div>
      </div>
      <HomeCoverage />
      <HomeProcess />
      <HomeLegal />
      <HomeAiWip />
    </div>
  );
}
