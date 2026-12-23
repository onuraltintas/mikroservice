import { ChangeDetectorRef, Component, inject, OnInit, OnDestroy, ChangeDetectionStrategy } from '@angular/core';
import { CommonModule } from '@angular/common';
import { Subject, takeUntil, forkJoin, timeout } from 'rxjs';
import { GamificationService } from '../../../core/services/gamification.service';
import { Achievement, UserAchievement } from '../../../core/models/gamification.model';
import { BadgeCardComponent } from '../../../shared/components/gamification/badge-card.component';

interface AchievementWithStatus extends Achievement {
  userAchievement?: UserAchievement;
}

@Component({
  selector: 'app-achievements',
  standalone: true,
  imports: [CommonModule, BadgeCardComponent],
  templateUrl: './achievements.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrl: './achievements.component.scss'
})
export class AchievementsComponent implements OnInit, OnDestroy {
  private readonly gamificationService = inject(GamificationService);
  private readonly changeDetector = inject(ChangeDetectorRef);
  private destroy$ = new Subject<void>();

  achievements: AchievementWithStatus[] = [];
  loading = true;
  loadFailed = false;
  selectedCategory: string = 'All';

  categories = [
    { value: 'All', label: 'Tümü', icon: 'workspace_premium' },
    { value: 'Reading', label: 'Okuma', icon: 'book' },
    { value: 'RSVP', label: 'RSVP', icon: 'speed' },
    { value: 'Exercise', label: 'Egzersiz', icon: 'fitness_center' },
    { value: 'Streak', label: 'Seri', icon: 'local_fire_department' },
    { value: 'Progress', label: 'İlerleme', icon: 'trending_up' },
    { value: 'Special', label: 'Özel', icon: 'stars' }
  ];

  ngOnInit(): void {
    this.loadAchievements();
  }

  ngOnDestroy(): void {
    this.destroy$.next();
    this.destroy$.complete();
  }

  loadAchievements(): void {
    this.loading = true;
    this.loadFailed = false;
    forkJoin({
      allAchievements: this.gamificationService.getAllAchievements(),
      userAchievements: this.gamificationService.getUserAchievements()
    })
      .pipe(timeout({ first: 15000 }), takeUntil(this.destroy$))
      .subscribe({
        next: ({ allAchievements, userAchievements }) => {
          const achList = Array.isArray(allAchievements) ? allAchievements : [];
          const uaList = Array.isArray(userAchievements) ? userAchievements : [];
          // Map user achievements to all achievements
          const withStatus: AchievementWithStatus[] = achList.map(achievement => {
            const userAchievement = uaList.find(
              ua => ua.achievementId === achievement.id
            );
            return {
              ...achievement,
              userAchievement
            };
          });
          // H19 (audit 30.10.2026): a badge that was deactivated later stays visible for the students who earned it.
          for (const userAchievement of uaList) {
            if (userAchievement.achievement && !withStatus.some(item => item.id === userAchievement.achievementId)) {
              withStatus.push({ ...userAchievement.achievement, userAchievement });
            }
          }
          this.achievements = withStatus.sort((a, b) => {
            // Define tier order
            const tierOrder: { [key: string]: number } = {
              'Bronze': 1,
              'Silver': 2,
              'Gold': 3,
              'Diamond': 4,
              'Special': 5
            };

            // Sort by tier first
            const aTierOrder = tierOrder[a.tier] || 999;
            const bTierOrder = tierOrder[b.tier] || 999;

            if (aTierOrder !== bTierOrder) {
              return aTierOrder - bTierOrder;
            }

            // Within same tier, sort by earned status (earned first)
            const aEarned = !!a.userAchievement;
            const bEarned = !!b.userAchievement;

            if (aEarned && !bEarned) return -1;
            if (!aEarned && bEarned) return 1;
            return 0;
          });
          this.loading = false;
          this.changeDetector.detectChanges();
        },
        error: (err) => {
          console.error('Error loading achievements:', err);
          this.loadFailed = true;
          this.loading = false;
          this.changeDetector.detectChanges();
        }
      });
  }

  get filteredAchievements(): AchievementWithStatus[] {
    if (this.selectedCategory === 'All') {
      return this.achievements;
    }
    return this.achievements.filter(a => a.category === this.selectedCategory);
  }

  get unlockedCount(): number {
    return this.achievements.filter(a => a.userAchievement).length;
  }

  get totalCount(): number {
    return this.achievements.length;
  }

  get progressPercentage(): number {
    if (this.totalCount === 0) return 0;
    return Math.round((this.unlockedCount / this.totalCount) * 100);
  }

  get totalXPEarned(): number {
    return this.achievements
      .filter(a => a.userAchievement)
      .reduce((sum, a) => sum + a.xpReward, 0);
  }

  getCategoryStats(category: string): { unlocked: number; total: number } {
    const categoryAchievements = this.achievements.filter(
      a => a.category === category
    );
    return {
      unlocked: categoryAchievements.filter(a => a.userAchievement).length,
      total: categoryAchievements.length
    };
  }

  selectCategory(category: string): void {
    this.selectedCategory = category;
  }

  getAchievementsByTier(tier: string): AchievementWithStatus[] {
    // Earned badges first, so the wall opens with what the student already has.
    return this.filteredAchievements.filter(a => a.tier === tier)
      .sort((a, b) => Number(!!b.userAchievement) - Number(!!a.userAchievement));
  }

  getTierLabel(tier: string): string {
    const tierMap: { [key: string]: string } = {
      'Bronze': 'Bronz',
      'Silver': 'Gümüş',
      'Gold': 'Altın',
      'Diamond': 'Elmas',
      'Special': 'Özel'
    };
    return tierMap[tier] || tier;
  }
}
