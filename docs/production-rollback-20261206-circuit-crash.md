# Production rollback — call dialog circuit crash, 6 December 2026

Taken before the deploy that stops floating windows from being moved out of the Blazor render tree. The image below was the healthy task on ECS before `:latest` moved. Restoring it brings back the crash where opening Call family kills the circuit and later clicks do nothing until refresh.

| | |
| --- | --- |
| Date | 2026-12-06 |
| Account / region | 041755786175 / us-east-1 |
| Cluster | medicalmanager |
| Service | medicalmanager-app |
| Task definition at backup | `medicalmanager-app:12` |
| Running task at backup | `arn:aws:ecs:us-east-1:041755786175:task/medicalmanager/607e42921159493db3fe5c7509fb46a5` |
| ECR repository | medicalmanager |
| Backup tag | `backup-20261206-pre-circuit-fix` |
| Image digest | `sha256:aa8cd0dd97857328e39cace569b473f3c44b342918e54604f4a5329dc555bac8` |
| Git branch | `registration-update-video-instruction-added` |
| Feature commit | `221a5e3` |

The task definition names `medicalmanager:latest`. After this deploy, `:latest` is a different image, so pointing the service at task definition revision 12 does not restore this build. Restore the backup tag instead. That registers a new task definition whose container image is the backup tag, then starts a new deployment. Other stack parameters stay at their previous values. Do not deregister task definitions or delete the backup image.

From the repo root, with the AWS CLI:

```powershell
$aws = "aws"
$image = "041755786175.dkr.ecr.us-east-1.amazonaws.com/medicalmanager:backup-20261206-pre-circuit-fix"

& $aws cloudformation deploy `
  --region us-east-1 `
  --stack-name medicalmanager `
  --template-file aws\cloudformation.yml `
  --capabilities CAPABILITY_NAMED_IAM `
  --parameter-overrides "ImageUri=$image"

& $aws ecs update-service `
  --region us-east-1 `
  --cluster medicalmanager `
  --service medicalmanager-app `
  --force-new-deployment
```

Confirm the new running task is HEALTHY and its image digest is `sha256:aa8cd0dd97857328e39cace569b473f3c44b342918e54604f4a5329dc555bac8`.

The feature commit message is "Keep floating windows in the Blazor tree so a call dialog render cannot kill the circuit." To return the git branch to the code that was in production before this deploy, check out `14e68f5`. Leave the backup image in ECR either way. The older images `backup-20261206-pre-click-lock` and `backup-20261128-pre-mobile-media` are unchanged.
