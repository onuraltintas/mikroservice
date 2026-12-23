// The groups of the staff side menu open and close (24.12.2026): open the section's group first when it is closed.
async function openLink(menu, link) {
  const toggle = menu.locator('.group').filter({ has: link }).locator('.group-toggle');
  await toggle.waitFor();
  if (await toggle.getAttribute('aria-expanded') !== 'true') await toggle.click();
  await link.click();
}

export const openStaffSection = (page, testId) => openLink(page.locator('staff-section-menu'), page.getByTestId(testId));

/** By the name on the menu; a link in a closed group is hidden from roles, so it is found by its text. */
export const openStaffSectionByName = (page, name) => openLink(page.locator('staff-section-menu'),
  page.locator('a').filter({ hasText: new RegExp(`^\\s*${name}\\s*$`) }));
