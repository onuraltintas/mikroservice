import {test,expect} from '@playwright/test';
import {studentShell} from '../support/coaching-student-shell.mjs';
// On phones the tables stack: each cell's accessible name starts with its column label, so match the value at the end.
const cell=(scope,value)=>scope.getByRole('cell',{name:new RegExp('(^|\\s)'+value.replace(/[.*+?^${}()|[\]\\]/g,'\\$&')+'$')});
// The teacher sections are links in the side menu; on phones the menu button opens it.
async function openSection(page,name){if(test.info().project.name==='mobile')await page.getByRole('button',{name:'Personel menüsünü aç',exact:true}).click();await page.getByRole('navigation',{name:'Öğretmen bölümleri',exact:true}).getByRole('link',{name,exact:true}).click();}
const token=role=>{const e=x=>Buffer.from(JSON.stringify(x)).toString('base64url');return`${e({alg:'HS256'})}.${e({sub:role==='Teacher'?'teacher':'student',role,platform_product:'coaching',exp:Math.floor(Date.now()/1000)+3600})}.fixture`;};
// T1 doubled the plan calendar scale: one minute is two pixels.
const pixelsPerMinute=2;
const calendar=page=>page.getByRole('region',{name:'Kayıtlı çalışma planı takvimi',exact:true});
const task=(id,start,minutes=30,lesson='Matematik')=>({id,title:lesson,plannedDate:'2027-01-04',plannedStartMinute:start,plannedMinutes:minutes,weeklyLessonId:lesson,lessonName:lesson,topicId:null,isPinned:false,isCompleted:false,actualMinutes:null,completedAt:null,outcomes:[{outcomeId:id,code:'TEST.'+id,name:'Korunan kazanım '+id,estimateId:'estimate',estimateNumber:2,allocatedMinutes:minutes,origin:'Catalog'}]});
async function fixture(browser,empty=false){
  let plan=empty?null:{id:'annual',version:4,title:'Takvim taşıma testi',status:'Active',weeklySource:{timeZoneId:'Europe/Istanbul',startDate:'2027-01-01',endDate:'2027-06-01',draftVersion:1,fingerprint:'saved'},tasks:[task('a',1080,15),task('b',1095,45),task('other',1110,30,'Türkçe')]};const writes=[];
  const contexts=[];
  async function context(role){const c=await browser.newContext({viewport:test.info().project.use.viewport,isMobile:test.info().project.use.isMobile,hasTouch:test.info().project.use.hasTouch,timezoneId:'Europe/Istanbul'});contexts.push(c);
    await c.route('**/api/**',async route=>{const req=route.request(),path=new URL(req.url()).pathname,body=req.method()==='GET'?null:req.postDataJSON(),ok=data=>route.fulfill({json:{success:true,data}}),bare=data=>route.fulfill({json:data});
      if(path.endsWith('/auth/refresh-token'))return bare({accessToken:token(role),expiresInMinutes:60,tokenType:'Bearer'});
      const shell=studentShell(route,path);if(shell)return shell;
      if(path.endsWith('/auth/staff-session/products'))return bare([{product:'coaching',roles:[role]}]);
      if(path.endsWith('/profiles/me'))return ok({student:{educationStatus:'Student',gradeLevel:8,isActive:true},memberships:[]});
      if(path.endsWith('/teachers/me/students'))return bare({items:[],totalCount:0,pageNumber:1,pageSize:25});
      if(path.endsWith('/study-overview'))return bare({items:[{studentId:'student',fullName:'Öğrenci Test',hasActivePlan:plan?.status==='Active',hasDraft:plan?.status==='Draft',completedTasks:plan?.tasks.filter(t=>t.isCompleted).length??0,pendingTasks:plan?.tasks.filter(t=>!t.isCompleted).length??0,overdueTasks:0,actualMinutes:plan?.tasks.reduce((s,t)=>s+(t.actualMinutes??0),0)??0,tasks:plan?.tasks.map(t=>({...t,taskId:t.id,planId:plan.id,isOverdue:false}))??[]}],totalCount:1,pageNumber:1,pageSize:25});
      if(path.endsWith('/plans')&&req.method()==='GET')return ok({items:plan?[plan]:[],totalCount:plan?1:0,pageNumber:1,pageSize:20});
      if(path.endsWith('/plans')&&req.method()==='POST'){writes.push({path,body});plan={id:'annual',version:0,title:body.title,status:'Draft',tasks:body.tasks.map((t,i)=>({...t,id:'new'+i,isCompleted:false,actualMinutes:null,completedAt:null}))};return ok(plan);}
      if(path.endsWith('/plans/annual')&&req.method()==='GET')return ok(plan);
      // 22.11.2026: a manual plan is made on its calendar: lessons for the dialog, then one task per save.
      if(path.endsWith('/learning-setup/catalog')||path.endsWith('/study-planning/setup/catalog'))return ok({curriculum:null,lessons:[{id:'math',name:'Matematik'}],topics:{items:[],totalCount:0,pageNumber:1,pageSize:50},missingDurationCount:0,warnings:[]});
      if(path.endsWith('/plans/annual/tasks')&&req.method()==='POST'){writes.push({path,body});expect(body.expectedVersion).toBe(plan.version);
        plan={...plan,version:plan.version+1,tasks:[...plan.tasks,{id:'new'+plan.tasks.length,title:body.title,plannedDate:body.plannedDate,plannedStartMinute:body.startMinute,plannedMinutes:body.plannedMinutes,topicId:null,isPinned:false,weeklyLessonId:body.lessonId,lessonName:'Matematik',isCompleted:false,actualMinutes:null,completedAt:null}]};return ok(plan);}
      if(/\/(publish|completion|calendar-move|title)$/.test(path)){
        writes.push({path,body});expect(body.expectedVersion).toBe(plan.version);
        if(path.endsWith('/publish'))plan={...plan,status:'Active',version:plan.version+1};
        else if(path.endsWith('/calendar-move')){const moving=plan.tasks.filter(t=>body.taskIds.includes(t.id)).sort((a,b)=>a.plannedStartMinute-b.plannedStartMinute),delta=body.startMinute-moving[0].plannedStartMinute;plan={...plan,version:plan.version+1,tasks:plan.tasks.map(t=>!body.taskIds.includes(t.id)?t:{...t,plannedDate:body.plannedDate,plannedStartMinute:t.plannedStartMinute+delta})};}
        else {const id=path.split('/').at(-2);plan={...plan,version:plan.version+1,tasks:plan.tasks.map(t=>t.id!==id?t:path.endsWith('/title')?{...t,title:body.title}:{...t,isCompleted:true,actualMinutes:body.actualMinutes,actualQuestions:body.actualQuestions,completedAt:'2027-01-04T17:00:00Z'})};}return ok(plan);
      }
      if(req.method()!=='GET')return route.fulfill({status:500,json:{message:'Unexpected write'}});return ok([]);
    });return c;
  }
  return{context,writes,get:()=>plan,close:async()=>{for(const c of contexts)await c.close();}};
}
async function dragTo(page,card,date,minute){
  // At two pixels per minute the drop hour can fall below the viewport; bring the hour grid to the top of the page first.
  await calendar(page).getByTestId('plan-time-scroller').evaluate(el=>el.scrollIntoView({block:'start'}));
  await card.scrollIntoViewIfNeeded();
  const box=await card.boundingBox(),track=await calendar(page).locator(`.day-track[data-date="${date}"]`).boundingBox();
  const offset=5;await page.mouse.move(box.x+box.width/2,box.y+offset);await page.mouse.down();await page.mouse.move(track.x+track.width/2,track.y+minute*pixelsPerMinute+offset,{steps:12});await page.mouse.up();
}
test('dragging moves all outcome pieces, rejects overlap, and keeps completed cards locked',async({browser})=>{
  const f=await fixture(browser),context=await f.context('Student'),page=await context.newPage();await page.clock.setFixedTime(new Date('2026-10-17T12:00:00Z'));
  try{
    // T4: the saved plan calendar is Planım's "Haftalık tablo" board behind the plan menu.
    await page.goto('http://127.0.0.1:4317/coaching-portal/plan?plan=annual');await page.locator('summary[aria-label="Plan işlemleri"]').click();await page.getByRole('button',{name:'Haftalık tablo',exact:true}).click();await expect(calendar(page)).toBeVisible();await calendar(page).getByRole('button',{name:'Gün',exact:true}).click();
    const card=()=>calendar(page).locator('.timed-block').filter({hasText:'Matematik'});await dragTo(page,card(),'2027-01-04',1200);
    await expect.poll(()=>f.writes.length).toBe(1);expect(f.writes[0].body).toEqual({expectedVersion:4,taskIds:['a','b'],plannedDate:'2027-01-04',startMinute:1200});await expect(card()).toContainText('20:00–21:00');
    expect(f.get().tasks[1].plannedStartMinute).toBe(1215);expect(f.get().tasks[0].outcomes[0].code).toBe('TEST.a');
    await dragTo(page,card(),'2027-01-04',1110);await expect(calendar(page).getByRole('alert')).toContainText('çakış');expect(f.writes).toHaveLength(1);await expect(card()).toContainText('20:00–21:00');
    await calendar(page).getByRole('button',{name:'Ay',exact:true}).click();const monthCard=calendar(page).locator('.month-block').filter({hasText:'Matematik'});await monthCard.scrollIntoViewIfNeeded();const source=await monthCard.boundingBox(),target=await calendar(page).locator('.month-day[data-date="2027-01-05"]').boundingBox();await page.mouse.move(source.x+source.width/2,source.y+source.height/2);await page.mouse.down();await page.mouse.move(target.x+target.width/2,target.y+target.height/2,{steps:12});await page.mouse.up();await expect.poll(()=>f.writes.length).toBe(2);expect(f.get().tasks[0].plannedDate).toBe('2027-01-05');expect(f.get().tasks[1].plannedStartMinute).toBe(1215);
    await calendar(page).getByRole('button',{name:'Gün ve saat değiştir',exact:true}).click();await calendar(page).getByRole('combobox',{name:'Ders',exact:true}).selectOption('a');await calendar(page).getByLabel('Yeni gün',{exact:true}).fill('2027-01-05');await calendar(page).getByLabel('Yeni saat',{exact:true}).fill('19:00');await calendar(page).getByRole('button',{name:'Taşımayı kaydet',exact:true}).click();await expect.poll(()=>f.writes.length).toBe(3);
    await calendar(page).getByLabel('Tarihe git',{exact:true}).fill('2027-01-05');await calendar(page).getByRole('button',{name:'Gün',exact:true}).click();await card().click();
    // The selected card lists its tasks as rows; a task's completion form is in its detail sheet.
    await expect(page.locator('.board-detail app-plan-task-row')).toHaveCount(2);await page.locator('.board-detail app-plan-task-row').first().getByRole('button',{name:'Matematik, ayrıntıları aç',exact:true}).click();const first=page.getByRole('dialog',{name:'Matematik',exact:true});await first.getByLabel('Gerçek süre (dk)',{exact:true}).fill('12');await first.getByLabel('Gerçek soru (isteğe bağlı)',{exact:true}).fill('0');await first.getByRole('button',{name:'Tamamla',exact:true}).click();await expect(first).toContainText('Tamamlandı, 12 dk');await first.getByRole('button',{name:'Kapat',exact:true}).click();
    await expect(card()).toContainText('Kısmen tamamlandı, 1/2');await expect(card()).not.toHaveClass(/moveable/);await page.screenshot({path:`../../artifacts/calendar-move-${test.info().project.name}.png`,fullPage:false});
  }finally{await f.close();}
});
test('teacher creates and corrects a timed plan and sees the students completion in bulk tracking',async({browser})=>{
  const f=await fixture(browser,true),teacher=await f.context('Teacher'),student=await f.context('Student'),page=await teacher.newPage();
  try{
    await page.goto('http://127.0.0.1:4318/?product=coaching');await openSection(page,'Çalışma takibi');await page.getByLabel('Başlangıç',{exact:true}).fill('2027-01-01');await page.getByLabel('Bitiş',{exact:true}).fill('2027-01-07');await page.getByRole('button',{name:'Listeyi yenile',exact:true}).click();await page.getByRole('button',{name:'Plan oluştur',exact:true}).click();const editor=page.locator('app-student-study-plans');
    await editor.getByRole('button',{name:'Yeni taslak',exact:true}).click();await expect(editor.getByTestId('draft-panel')).toContainText('Boş taslak');
    await editor.getByRole('button',{name:'＋ Çalışma ekle',exact:true}).click();const add=page.getByRole('dialog',{name:'Çalışma ekle',exact:true});await expect(add.getByRole('combobox',{name:'Ders',exact:true})).toHaveValue(/math/);
    await add.getByLabel('Çalışma başlığı',{exact:true}).fill('Matematik');await add.getByLabel('Gün',{exact:true}).fill('2027-01-04');await add.getByLabel('Başlangıç',{exact:true}).fill('18:00');await add.getByRole('button',{name:'Kaydet',exact:true}).click();await expect(add).toHaveCount(0);
    await editor.getByRole('checkbox',{name:/kontrol ettim, yayımlamayı onaylıyorum/}).check();await editor.getByRole('button',{name:'Planı yayımla',exact:true}).click();
    await editor.getByLabel('Çalışma başlığını düzelt',{exact:true}).fill('Matematik tekrarı');await editor.getByRole('button',{name:'Başlığı kaydet',exact:true}).click();await expect(editor.getByRole('heading',{name:'Matematik tekrarı',exact:true})).toBeVisible();
    const s=await student.newPage();await s.goto('http://127.0.0.1:4317/coaching-portal/plan?plan=annual');await s.getByRole('button',{name:/^Matematik tekrarı, (Elle eklenen, )?ayrıntıları aç$/}).click();const sheet=s.getByRole('dialog',{name:'Matematik tekrarı',exact:true});await sheet.getByLabel('Gerçek süre (dk)',{exact:true}).fill('12');await sheet.getByLabel('Gerçek soru (isteğe bağlı)',{exact:true}).fill('0');await sheet.getByRole('button',{name:'Tamamla',exact:true}).click();await expect(sheet.getByText('Tamamlandı, 12 dk',{exact:false})).toBeVisible();
    await editor.getByRole('button',{name:'Planı yenile',exact:true}).click();await expect(editor.getByText('Tamamlandı, 12 dk',{exact:false})).toBeVisible();await page.getByRole('button',{name:'Toplu takibe dön',exact:true}).click();await expect(page.getByRole('button',{name:'1 tamamlanan',exact:true})).toBeVisible();expect(f.get().tasks[0].actualQuestions).toBe(0);
    await page.getByRole('combobox',{name:'Göster',exact:true}).selectOption('completed');await expect(cell(page,'Matematik tekrarı')).toBeVisible();await expect(page.getByRole('row',{name:/Matematik tekrarı/})).toContainText('30 dk, Gerçek 12 dk');await page.screenshot({path:`../../artifacts/calendar-teacher-${test.info().project.name}.png`,fullPage:false});await page.getByRole('button',{name:'İlgili planı aç',exact:true}).click();await expect(editor.getByText('Tamamlandı, 12 dk',{exact:false})).toBeVisible();
  }finally{await f.close();}
});
// 22.11.2026: a student without a teacher and without a plan makes one by hand on an empty calendar and publishes it.
test('an independent student starts an empty plan on the calendar, adds work with questions and a note, and publishes it',async({browser})=>{
  const f=await fixture(browser,true),student=await f.context('Student'),page=await student.newPage();
  try{
    await page.goto('http://127.0.0.1:4317/coaching-portal/plan');await expect(page.getByRole('heading',{name:'Henüz bir planın yok',exact:true})).toBeVisible();
    await page.getByRole('button',{name:'Takvimde kendim hazırlayacağım',exact:true}).click();
    const box=page.getByTestId('draft-panel');await expect(box).toContainText('Boş taslak');await expect(page.getByTestId('draft-guide')).toHaveAttribute('open','');
    await expect(page.getByTestId('draft-empty-publish')).toContainText('en az bir çalışma ekle');
    await calendar(page).getByRole('button',{name:'＋ Çalışma ekle',exact:true}).click();const add=page.getByRole('dialog',{name:'Çalışma ekle',exact:true});
    await add.getByLabel('Çalışma başlığı',{exact:true}).fill('TEST kesirler');await add.getByLabel('Gün',{exact:true}).fill('2027-01-04');await add.getByLabel('Başlangıç',{exact:true}).fill('18:00');
    await add.getByLabel('Planlanan soru (isteğe bağlı)',{exact:true}).fill('20');await add.getByLabel('Not / sayfa (isteğe bağlı)',{exact:true}).fill('Kitap s. 20');
    await add.getByRole('button',{name:'Kaydet',exact:true}).click();await expect(add).toHaveCount(0);
    expect(f.writes.at(-1).body).toEqual(expect.objectContaining({title:'TEST kesirler',plannedDate:'2027-01-04',startMinute:1080,lessonId:'math',plannedQuestions:20,sourceName:'Kitap s. 20'}));
    await expect(box).toContainText('1 çalışma, toplam 30 dk');
    // The calendar goes to the day of the saved work (it opened on today); the draft shows no completion count.
    await expect(calendar(page).locator('.timed-block').filter({hasText:'Matematik'})).toHaveCount(1);await expect(page.locator('.plan-head .progress')).toHaveCount(0);
    await page.screenshot({path:`../../artifacts/student-manual-draft-${test.info().project.name}.png`,fullPage:true});
    await page.getByRole('checkbox',{name:'Planımı kontrol ettim, yayımlamayı onaylıyorum.',exact:true}).check();await page.getByRole('button',{name:'Planı yayımla',exact:true}).click();
    await expect(page.locator('.plan-head .plan-status')).toContainText('Aktif');await expect(page.getByTestId('draft-panel')).toHaveCount(0);
  }finally{await f.close();}
});
