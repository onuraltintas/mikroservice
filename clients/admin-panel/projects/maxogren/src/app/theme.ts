import { Injectable, signal } from '@angular/core';

/** Light or dark, kept in localStorage 'theme' like the other eduivme apps (theme-boot.js applies it before start-up). */
@Injectable({ providedIn: 'root' })
export class ThemeService {
  readonly dark = signal(typeof document !== 'undefined' && document.documentElement.classList.contains('dark'));

  toggle(): void {
    const dark = !this.dark();
    this.dark.set(dark);
    document.documentElement.classList.toggle('dark', dark);
    document.documentElement.style.colorScheme = dark ? 'dark' : 'light';
    try { localStorage.setItem('theme', dark ? 'dark' : 'light'); } catch { /* storage blocked */ }
  }
}
