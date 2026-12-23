import { Component, OnInit, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { Meta, Title } from '@angular/platform-browser';
import { Router, RouterLink } from '@angular/router';
import { ThemeService } from '../theme';
import { SITE_ICONS, SiteApi, SiteEntry, SiteHome, siteLink } from '../site-api';

/**
 * maxogren.eduivme.com before sign-in (11.12.2026): every word comes from site-service and is edited in the admin panel
 * (Web siteleri › maxöğren sitesi), as on eduivme.com and maxkampus.com. A visitor who is signed in sees the panel instead.
 */
@Component({
  selector: 'mo-landing', standalone: true, imports: [RouterLink],
  template: `<div class="lp">
    <header class="lp-top">
      <div class="lp-wrap lp-bar">
        <a routerLink="/" class="lp-brand" aria-label="maxöğren ana sayfa">
          <img src="brand/maxogren.svg" alt="" width="36" height="36"><span><strong>{{ site()?.title || 'maxöğren' }}</strong><small>{{ site()?.subtitle || 'bir eduivme markası' }}</small></span></a>
        <nav class="lp-menu" aria-label="Site menüsü">
          @for (m of header(); track m.id) { <a [href]="href(m.linkUrl)" (click)="go($event, m.linkUrl)">{{ m.title }}</a> }
        </nav>
        <div class="lp-actions">
          <button type="button" class="lp-theme" (click)="theme.toggle()" [attr.aria-label]="theme.dark() ? 'Açık temaya geç' : 'Koyu temaya geç'" [attr.aria-pressed]="theme.dark()">
            <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M21 12.8A9 9 0 1 1 11.2 3a7 7 0 0 0 9.8 9.8z"/></svg></button>
          <a class="button" routerLink="/giris">Giriş yap</a>
          <a class="button primary" routerLink="/kayit">Kayıt ol</a>
        </div>
      </div>
    </header>

    <main id="icerik">
      @if (error()) { <div class="lp-wrap"><p class="alert" role="alert">{{ error() }} <button type="button" (click)="load()">Yeniden dene</button></p></div> }
      <section class="lp-hero" aria-labelledby="hero-title">
        <span class="lp-glow lp-glow--a" aria-hidden="true"></span><span class="lp-glow lp-glow--b" aria-hidden="true"></span>
        <div class="lp-wrap lp-hero-grid">
          <div class="lp-hero-text">
            @if (hero()?.subtitle) { <p class="lp-kicker reveal">{{ hero()!.subtitle }}</p> }
            <h1 id="hero-title" class="reveal">{{ hero()?.title || 'Her konu, adım adım.' }}</h1>
            @if (hero()?.body) { <p class="lp-lead reveal">{{ hero()!.body }}</p> }
            <div class="lp-cta reveal">
              <a class="button primary lp-big" [href]="href(hero()?.linkUrl || '/kayit')" (click)="go($event, hero()?.linkUrl || '/kayit')">{{ hero()?.linkLabel || 'Hesabını aç' }}</a>
              @if (hero()?.secondaryLinkUrl) { <a class="button lp-big" [href]="href(hero()!.secondaryLinkUrl)" (click)="go($event, hero()!.secondaryLinkUrl)">{{ hero()!.secondaryLinkLabel }}</a> }
            </div>
          </div>
          <div class="lp-visual" aria-hidden="true">
            @if (hero()?.imageUrl) { <img class="lp-hero-img" [src]="hero()!.imageUrl" alt=""> }
            @else {
              <div class="lp-sample">
                <p class="lp-sample-top"><strong>Bugün sıradaki</strong><span>Veri Analizi</span></p>
                <ol>
                  <li data-state="done"><span class="lp-dot"></span><span><strong>Anlatım</strong> Grafik okuma, 6 dk</span></li>
                  <li data-state="now"><span class="lp-dot"></span><span><strong>Etkinlik</strong> Sütun grafiği kur</span><em>Şimdi</em></li>
                  <li><span class="lp-dot"></span><span><strong>Test</strong> Konu testi, 10 soru</span></li>
                </ol>
                <span class="lp-track"><span class="lp-fill"></span></span>
              </div>
              <span class="lp-badge lp-badge--a">Ödev: 2 gün kaldı</span>
              <span class="lp-badge lp-badge--b">Eksik kazanım: 2</span>
            }
          </div>
        </div>
      </section>

      @if (features().length) {
        <section class="lp-section lp-wrap" id="ozellikler" aria-labelledby="features-title">
          <h2 id="features-title">{{ section('features')?.title || 'Özellikler' }}</h2>
          @if (section('features')?.body) { <p class="lp-section-lead">{{ section('features')!.body }}</p> }
          <div class="lp-features">
            @for (f of features(); track f.id; let i = $index) {
              <article class="card lp-feature reveal" [attr.data-tone]="tones[i % tones.length]">
                <span class="lp-icon"><svg viewBox="0 0 24 24" aria-hidden="true"><path [attr.d]="icon(f.icon)"/></svg></span>
                <h3>{{ f.title }}</h3><p>{{ f.body }}</p>
              </article>
            }
          </div>
        </section>
      }

      @if (steps().length) {
        <section class="lp-band" id="adimlar" aria-labelledby="steps-title">
          <div class="lp-wrap">
            <h2 id="steps-title">{{ section('steps')?.title || 'Nasıl çalışılır' }}</h2>
            @if (section('steps')?.body) { <p class="lp-section-lead">{{ section('steps')!.body }}</p> }
            <ol class="lp-steps">
              @for (s of steps(); track s.id; let i = $index) {
                <li class="reveal"><span class="lp-num">{{ i + 1 }}</span><h3>{{ s.title }}</h3><p>{{ s.body }}</p></li>
              }
            </ol>
          </div>
        </section>
      }

      @if (audiences().length) {
        <section class="lp-section lp-wrap" id="kimler-icin" aria-labelledby="aud-title">
          <h2 id="aud-title">{{ section('audiences')?.title || 'Kimler için' }}</h2>
          @if (section('audiences')?.body) { <p class="lp-section-lead">{{ section('audiences')!.body }}</p> }
          <div class="lp-audiences">
            @for (a of audiences(); track a.id; let i = $index) {
              <article class="card lp-audience reveal" [attr.data-tone]="tones[(i + 1) % tones.length]">
                <span class="lp-icon"><svg viewBox="0 0 24 24" aria-hidden="true"><path [attr.d]="icon(a.icon)"/></svg></span>
                <h3>{{ a.title }}</h3><p>{{ a.body }}</p>
                @if (a.linkUrl) { <a [href]="href(a.linkUrl)" (click)="go($event, a.linkUrl)">{{ a.linkLabel || 'Aç' }}</a> }
              </article>
            }
          </div>
        </section>
      }

      @if (faqs().length) {
        <section class="lp-section lp-wrap lp-faq" id="sss" aria-labelledby="faq-title">
          <h2 id="faq-title">{{ section('faq')?.title || 'Sık sorulanlar' }}</h2>
          @for (q of faqs(); track q.id) { <details class="card"><summary>{{ q.title }}</summary><p>{{ q.body }}</p></details> }
        </section>
      }

      @if (section('cta'); as c) {
        <section class="lp-wrap" aria-labelledby="cta-title">
          <div class="lp-final">
            <h2 id="cta-title">{{ c.title }}</h2>
            @if (c.body) { <p>{{ c.body }}</p> }
            @if (c.linkUrl) { <a class="button lp-big lp-final-btn" [href]="href(c.linkUrl)" (click)="go($event, c.linkUrl)">{{ c.linkLabel || 'Hesabını aç' }}</a> }
          </div>
        </section>
      }
    </main>

    <footer class="lp-foot">
      <div class="lp-wrap lp-foot-grid">
        <div><strong>{{ site()?.title || 'maxöğren' }}</strong>@if (site()?.body) { <p>{{ site()!.body }}</p> }</div>
        <nav aria-label="Alt bilgi">@for (m of footer(); track m.id) { <a [href]="href(m.linkUrl)" (click)="go($event, m.linkUrl)">{{ m.title }}</a> }</nav>
      </div>
      <p class="lp-wrap lp-copy">© {{ year }} eduivme</p>
    </footer>
  </div>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`
    :host{display:block}
    main{max-width:none;padding:0;margin:0}
    .lp{--lp-max:1160px;background:var(--ds-bg);color:var(--ds-text)}
    .lp-wrap{max-width:var(--lp-max);margin:0 auto;padding:0 clamp(16px,4vw,32px);box-sizing:border-box}
    .lp-top{position:sticky;top:0;z-index:5;background:color-mix(in srgb,var(--ds-bg) 88%,transparent);backdrop-filter:blur(10px);border-bottom:1px solid var(--ds-line)}
    .lp-bar{display:flex;align-items:center;gap:20px;min-height:68px}
    .lp-brand{display:flex;align-items:center;gap:10px;color:var(--ds-text);text-decoration:none}
    .lp-brand span{display:grid;line-height:1.15}.lp-brand strong{font-size:19px}.lp-brand small{font-size:12px;color:var(--ds-muted)}
    .lp-menu{display:flex;gap:4px;margin-left:auto}
    .lp-menu a{padding:10px 12px;border-radius:var(--ds-radius-control);color:var(--ds-text);text-decoration:none;font-weight:500}
    .lp-menu a:hover{background:var(--ds-soft)}
    .lp-actions{display:flex;gap:8px;align-items:center}
    .lp-theme{width:44px;padding:0;justify-content:center}.lp-theme svg{width:20px;height:20px;fill:none;stroke:currentColor;stroke-width:2}
    .lp-hero{position:relative;overflow:hidden;padding:clamp(40px,7vw,88px) 0}
    .lp-glow{position:absolute;border-radius:50%;filter:blur(70px);opacity:.6;pointer-events:none}
    .lp-glow--a{width:520px;height:520px;right:-140px;top:-160px;background:var(--mo-auth-glow-a)}
    .lp-glow--b{width:380px;height:380px;left:-140px;bottom:-140px;background:var(--mo-auth-glow-b)}
    .lp-hero-grid{position:relative;display:grid;grid-template-columns:minmax(0,1.1fr) minmax(0,.9fr);gap:48px;align-items:center}
    .lp-kicker{display:inline-block;margin:0 0 14px;padding:6px 12px;border-radius:999px;background:var(--ds-surface);color:var(--ds-primary);font-weight:600;font-size:14px}
    .lp-hero h1{font-size:clamp(36px,5.4vw,60px);line-height:1.05;letter-spacing:-.025em;margin:0 0 18px;text-wrap:balance}
    .lp-lead{font-size:19px;line-height:1.6;color:var(--ds-muted);max-width:560px;margin:0 0 26px}
    .lp-cta{display:flex;flex-wrap:wrap;gap:10px}.lp-big{min-height:52px;padding:0 24px;font-size:17px}
    .lp-visual{position:relative;justify-self:center;width:min(100%,420px)}
    .lp-hero-img{width:100%;border-radius:20px;box-shadow:var(--ds-shadow)}
    .lp-sample{background:var(--ds-surface);border-radius:20px;padding:22px;box-shadow:var(--ds-shadow);display:grid;gap:14px}
    .lp-sample-top{display:flex;justify-content:space-between;margin:0}.lp-sample-top span{color:var(--ds-muted)}
    .lp-sample ol{list-style:none;margin:0;padding:0;display:grid;gap:10px}
    .lp-sample li{display:flex;align-items:center;gap:12px;padding:12px;border-radius:12px;background:var(--ds-bg);font-size:15px}
    .lp-sample li span:nth-child(2){flex:1}.lp-sample li strong{display:block}
    .lp-sample li[data-state='now']{outline:2px solid var(--ds-primary)}
    .lp-sample em{font-style:normal;font-size:13px;font-weight:700;padding:3px 10px;border-radius:999px;background:var(--ds-primary);color:var(--ds-on-primary)}
    .lp-dot{width:14px;height:14px;border-radius:50%;background:var(--ds-line);flex:none}
    .lp-sample li[data-state='done'] .lp-dot{background:var(--ds-success)}.lp-sample li[data-state='now'] .lp-dot{background:var(--ds-accent)}
    .lp-track{height:8px;border-radius:4px;background:var(--ds-line);overflow:hidden}
    .lp-fill{display:block;height:100%;width:34%;background:var(--ds-primary);transform-origin:left;animation:lp-grow 1s cubic-bezier(.22,1,.36,1) .4s both}
    @keyframes lp-grow{from{transform:scaleX(0)}to{transform:scaleX(1)}}
    .lp-badge{position:absolute;padding:7px 12px;border-radius:999px;font-size:13px;font-weight:700;box-shadow:var(--ds-shadow);white-space:nowrap}
    .lp-badge--a{top:-14px;right:-10px;background:var(--ds-warning-soft);color:var(--ds-warning)}
    .lp-badge--b{bottom:-14px;left:22px;background:var(--ds-success-soft);color:var(--ds-success)}
    .lp-section{padding:clamp(40px,6vw,72px) clamp(16px,4vw,32px)}
    .lp-section h2,.lp-band h2{font-size:clamp(26px,3.4vw,36px);letter-spacing:-.015em;margin:0 0 8px}
    .lp-section-lead{color:var(--ds-muted);font-size:17px;margin:0 0 28px;max-width:640px}
    .lp-features{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:16px}
    .lp-feature h3,.lp-audience h3{margin:14px 0 6px;font-size:18px}.lp-feature p,.lp-audience p{margin:0;color:var(--ds-muted)}
    .lp-feature,.lp-audience{transition:transform .2s ease}.lp-feature:hover,.lp-audience:hover{transform:translateY(-3px)}
    .lp-icon{display:grid;place-items:center;width:46px;height:46px;border-radius:12px;background:var(--tone-bg);color:var(--tone-fg)}
    .lp-icon svg{width:24px;height:24px;fill:none;stroke:currentColor;stroke-width:1.8;stroke-linecap:round;stroke-linejoin:round}
    [data-tone='math']{--tone-bg:var(--ds-math-bg);--tone-fg:var(--ds-math-fg)}[data-tone='turkish']{--tone-bg:var(--ds-turkish-bg);--tone-fg:var(--ds-turkish-fg)}
    [data-tone='science']{--tone-bg:var(--ds-science-bg);--tone-fg:var(--ds-science-fg)}[data-tone='violet']{--tone-bg:var(--mo-violet-bg);--tone-fg:var(--mo-violet-fg)}
    [data-tone='warning']{--tone-bg:var(--ds-warning-soft);--tone-fg:var(--ds-warning)}[data-tone='primary']{--tone-bg:var(--ds-soft);--tone-fg:var(--ds-primary)}
    .lp-band{background:var(--mo-side);color:var(--mo-side-text);padding:clamp(44px,6vw,76px) 0}
    .lp-band .lp-section-lead{color:var(--mo-hero-muted)}
    .lp-steps{list-style:none;margin:0;padding:0;display:grid;grid-template-columns:repeat(auto-fit,minmax(200px,1fr));gap:16px}
    .lp-steps li{padding:22px;border-radius:16px;background:var(--mo-side-hover)}
    .lp-steps h3{margin:12px 0 6px}.lp-steps p{margin:0;color:var(--mo-hero-muted)}
    .lp-num{display:grid;place-items:center;width:40px;height:40px;border-radius:50%;background:var(--ds-accent);color:var(--ds-on-accent);font-weight:700}
    .lp-audiences{display:grid;grid-template-columns:repeat(auto-fit,minmax(240px,1fr));gap:16px}
    .lp-audience a{display:inline-flex;align-items:center;min-height:44px;margin-top:8px;font-weight:600}
    .lp-faq details{margin-bottom:10px;padding:0}.lp-faq summary{cursor:pointer;padding:18px 20px;font-weight:600;min-height:44px}
    .lp-faq details p{margin:0;padding:0 20px 18px;color:var(--ds-muted)}
    .lp-final{margin:12px 0 56px;padding:clamp(28px,5vw,52px);border-radius:24px;background:var(--mo-hero);color:var(--mo-on-hero);text-align:center}
    .lp-final h2{margin:0 0 8px;font-size:clamp(26px,3.4vw,36px)}.lp-final p{margin:0 auto 22px;max-width:560px;color:var(--mo-hero-muted)}
    .lp-final-btn{background:var(--ds-accent);border-color:var(--ds-accent);color:var(--ds-on-accent);font-weight:700}
    .lp-foot{border-top:1px solid var(--ds-line);padding:32px 0 20px;background:var(--ds-surface)}
    .lp-foot-grid{display:flex;flex-wrap:wrap;justify-content:space-between;gap:20px;text-align:left}.lp-copy{text-align:left}.lp-foot p{color:var(--ds-muted);max-width:460px}
    .lp-foot nav{display:flex;flex-wrap:wrap;gap:4px 18px}.lp-foot nav a{display:inline-flex;align-items:center;min-height:44px}
    .lp-copy{color:var(--ds-muted);font-size:14px}
    @media (max-width:960px){.lp-menu{display:none}.lp-hero-grid{grid-template-columns:1fr}.lp-features{grid-template-columns:repeat(2,minmax(0,1fr))}}
    @media (max-width:560px){.lp-features{grid-template-columns:1fr}.lp-actions .button:not(.primary){display:none}.lp-badge--a{right:4px}}
    @media (prefers-reduced-motion:reduce){.lp-fill{animation:none}.lp-feature,.lp-audience{transition:none}}`]
})
export class LandingPage implements OnInit {
  private readonly api = inject(SiteApi);
  private readonly title = inject(Title);
  private readonly meta = inject(Meta);
  readonly theme = inject(ThemeService);
  readonly home = signal<SiteHome | null>(null);
  readonly error = signal('');
  readonly year = new Date().getFullYear();
  readonly tones = ['primary', 'math', 'science', 'turkish', 'violet', 'warning'];

  readonly site = computed(() => this.home()?.site ?? null);
  readonly hero = computed(() => this.home()?.hero ?? null);
  readonly features = computed(() => this.home()?.features ?? []);
  readonly steps = computed(() => this.home()?.steps ?? []);
  readonly audiences = computed(() => this.home()?.audiences ?? []);
  readonly faqs = computed(() => this.home()?.faqs ?? []);
  readonly header = computed(() => (this.home()?.menus ?? []).filter(m => m.category === 'header'));
  readonly footer = computed(() => (this.home()?.menus ?? []).filter(m => m.category === 'footer'));

  private readonly router = inject(Router);

  ngOnInit(): void { this.load(); }

  load(): void {
    this.error.set('');
    this.api.home().subscribe({
      next: home => {
        this.home.set(home);
        const seoTitle = home.site?.seoTitle || 'maxöğren';
        this.title.setTitle(seoTitle);
        if (home.site?.seoDescription) this.meta.updateTag({ name: 'description', content: home.site.seoDescription });
      },
      error: () => this.error.set('Sayfanın içeriği şu an yüklenemedi. Giriş yapabilir ya da biraz sonra yeniden deneyebilirsin.')
    });
  }

  section(slug: string): SiteEntry | null { return this.home()?.sections.find(s => s.slug === slug) ?? null; }
  icon(name: string | null): string { return SITE_ICONS[name ?? ''] ?? SITE_ICONS['star']; }

  href(url: string | null | undefined): string | null {
    const link = siteLink(url);
    if (!link) return null;
    return link.kind === 'external' ? link.href : link.kind === 'anchor' ? '#' + link.fragment : link.path;
  }

  /** A path inside maxöğren goes through the router; an anchor scrolls; an outside address opens as a normal link. */
  go(event: MouseEvent, url: string | null | undefined): void {
    const link = siteLink(url);
    if (!link || link.kind === 'external' || event.ctrlKey || event.metaKey || event.shiftKey) return;
    event.preventDefault();
    if (link.kind === 'anchor') {
      document.getElementById(link.fragment)?.scrollIntoView({ behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth' });
      return;
    }
    void this.router.navigateByUrl(link.path);
  }
}
