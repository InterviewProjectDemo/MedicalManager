# Production rollback — call dialog click lock, 6 December 2026

Taken before the call dialog click-lock deploy. The image below was the healthy task on ECS before `:latest` moved. Restoring it brings back the freeze where closing Call family leaves the page unable to take clicks.

| | |
| --- | --- |
| Date | 2026-12-06 |
| Account / region | 041755786175 / us-east-1 |
| Cluster | medicalmanager |
| Service | medicalmanager-app |
| Task definition at backup | `medicalmanager-app:12` |
| Running task at backup | `arn:aws:ecs:us-east-1:041755786175:task/medicalmanager/d31a956a834a4bfe8b6d56a09ff24480` |
| ECR repository | medicalmanager |
| Backup tag | `backup-20261206-pre-click-lock` |
| Image digest | `sha256:fa10befbc44f01d94515cdbc1d51b6e2bc74a8e3013b51a147ddcf2bcce8ff59` |
| Git branch | `registration-update-video-instruction-added` |
| Feature commit | `f363db8` |

The task definition names `medicalmanager:latest`. After this deploy, `:latest` is a different image, so pointing the service at task definition revision 12 does not restore this build. Restore the backup tag instead. That registers a new task definition whose container image is the backup tag, then starts a new deployment. Other stack parameters stay at their previous values. Do not deregister task definitions or delete the backup image.

From the repo root, with the AWS CLI:

```powershell
$aws = "aws"
$image = "041755786175.dkr.ecr.us-east-1.amazonaws.com/medicalmanager:backup-20261206-pre-click-lock"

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

Confirm the new running task is HEALTHY and its image digest is `sha256:fa10befbc44f01d94515cdbc1d51b6e2bc74a8e3013b51a147ddcf2bcce8ff59`.

The feature commit message is "Release pointer capture when the call dialog closes so clicks keep working." To return the git branch to the code that was in production before this deploy, check out `324bea4`. Leave the backup image in ECR either way. The older image `backup-20261128-pre-mobile-media` is unchanged.
