import { DOCUMENT } from '@angular/common';
import { inject } from '@angular/core';
import { CanMatchFn } from '@angular/router';

/** maxkoc.com and www.maxkoc.com show the public Koçluk site at their root (29.11.2026); other addresses do not. */
export const maxkocSiteHost: CanMatchFn = () =>
  /^(www\.)?maxkoc\.com$/i.test((inject(DOCUMENT).location?.hostname ?? '').replace(/\.$/, ''));
