import type { ArticleSection } from "./newsView";

/** Thân bài dạng văn bản thuần đã tách mục (React tự thoát ký tự; không chèn HTML). */
export function Article({ sections, headingLevel = 2 }: { sections: readonly ArticleSection[]; headingLevel?: 2 | 3 }) {
  const H = headingLevel === 2 ? "h2" : "h3";
  return (
    <div className="article">
      {sections.map((s) => (
        <section key={s.id} id={s.id} className="article__sec" aria-labelledby={s.heading ? `${s.id}-h` : undefined}>
          {s.heading ? (
            <H id={`${s.id}-h`} className="article__h">
              {s.heading}
            </H>
          ) : null}
          {s.paragraphs.map((p, i) => (
            <p key={i} className="article__p">
              {p}
            </p>
          ))}
        </section>
      ))}
    </div>
  );
}
